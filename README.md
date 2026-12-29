# AspireLlmMetrics

.NET 10 / Aspire application featuring a Blazor interface, Ollama chat through Agent Framework,
Tempo traces, Loki logs, and Prometheus metrics visualized in Grafana.
It also includes a RabbitMQ 4.3 messaging pipeline with a producer API and a consumer worker.

## Getting started

Prerequisites: the .NET 10 SDK, Docker running, and Ollama accessible on the host machine.
The default model is `granite4.2:8b`; it must be installed in Ollama.
Configure `LLM:Model` and `LLM:Endpoint` in the API's appsettings files,
or through the `LLM__Model` and `LLM__Endpoint` environment variables.

```powershell
dotnet run --project AspireLlmMetrics.AppHost --launch-profile http
```

Open `webfrontend` from the Aspire dashboard. The AppHost also starts
the API, the OpenTelemetry collector, Loki, Tempo, Prometheus, and Grafana.
The `https` profile requires a trusted .NET development certificate.
Grafana is available at http://localhost:3000 with the existing local configuration.
The **LLM - Requêtes et tokens** dashboard (LLM requests and tokens) is provisioned automatically.
Rates start appearing after several metric exports.

## Chat endpoints

- `POST /chat`: JSON `{ "prompt": "Hello" }`, returning a complete response with metrics.
- `POST /agents/chat`: the streaming AG-UI protocol used by the interface.

Both endpoints use the same instrumented client. Metrics count calls to the LLM
provider: one attempt, followed by a success, an error, or a cancellation.
If a future agent makes multiple LLM calls, each call will be counted separately.
Caller-requested cancellations and abandoned streams are tracked separately from
errors; a provider timeout without caller cancellation is still treated as an error.
Durations are expressed in seconds and include the `llm.outcome` label.
Tokens and throughput are recorded for successfully completed calls.
The cold start counter uses a model loading time greater than 100 ms as a heuristic.

Loki writes to the `loki-data` volume mounted at `/var/loki`. A one-off container sets up the volume permissions for Loki's non-root user (UID 10001).
Existing logs written to `/tmp/loki` are not migrated automatically.
Tempo exports its derived metrics to Prometheus's remote write receiver.

## Verification

```powershell
dotnet build AspireLlmMetrics.slnx
dotnet test --project AspireLlmMetrics.Tests/AspireLlmMetrics.Tests.csproj
```

The tests use a simulated provider: they cover the JSON and AG-UI endpoints
with the frontend client, token counts, errors, and cancellations, without Docker
or an Ollama model. The solution includes the frontend so that its compilation
is checked alongside the other projects.

## RabbitMQ: development and production topology

The messaging pipeline consists of:

- `AspireLlmMetrics.ProducerApi`: `POST /messages`, publishing persistent messages with publisher confirms.
- `AspireLlmMetrics.Worker`: a background consumer with manual acknowledgements and bounded retries.
- `AspireLlmMetrics.Messaging`: the shared contract, connection lifecycle, and queue declarations.

| Mode | RabbitMQ nodes | Queue replicas | Required majority |
| --- | --- | --- | --- |
| `dev` | 1 | 1 | 1 (no redundancy) |
| `production` | 3 | 3 | 2 (one broker may be unavailable) |

Both `work-items` and `work-items.dead-letter` are durable quorum queues.
The three production nodes form one cluster using stable node names and a shared Erlang cookie.
Each node has its own persistent Docker volume. Development and production volumes are separate,
so switching modes does not shrink an existing three-member quorum to a single node.
Messages are not transferred between modes.

Run the complete application in either mode:

```powershell
dotnet run --project AspireLlmMetrics.AppHost --launch-profile dev
dotnet run --project AspireLlmMetrics.AppHost --launch-profile production
```

Run only RabbitMQ, the producer, and the worker (without Ollama or the observability stack):

```powershell
dotnet run --project AspireLlmMetrics.AppHost --launch-profile dev -- --Messaging:Only=true
dotnet run --project AspireLlmMetrics.AppHost --launch-profile production -- --Messaging:Only=true
```

Run one profile at a time. `RabbitMQ:Mode` (or the `RabbitMQ__Mode` environment variable)
can also select `dev` or `production`. Without an explicit mode, a Development host selects
`dev`, and other environments select `production`. Unknown mode values fail at startup.
The launch profiles select the **RabbitMQ topology** while keeping the local Aspire development
environment. Three containers on one Docker host demonstrate broker failover; they do not
provide resilience against failure of that host. A deployment across hosts needs stable network
names, separate persistent storage, TLS, and access controls appropriate to that environment.

### Publish and consume

Open `producer-api` and the brokers' management endpoints from the Aspire dashboard.
The producer's default local HTTP URL is `http://localhost:5260`.

```powershell
$message = @{
    content = 'Process this message'
    messageId = [guid]::NewGuid().ToString()
} | ConvertTo-Json

Invoke-RestMethod http://localhost:5260/messages -Method Post `
    -ContentType 'application/json' -Body $message
```

`messageId` is optional. The API returns `202` with the message ID only after broker confirmation.
An unconfirmed publication returns `503`; its delivery is uncertain, so retries should reuse
the message ID. Content must contain 1–16384 characters. This API publishes background work;
it does not replace the existing LLM chat endpoints.

The sample `LoggingMessageHandler` logs the ID and content length, then the worker acknowledges
the delivery. Replace this handler with the required business processing. Delivery is **at least
once**, not exactly once: implement durable deduplication using `WorkMessage.Id` when the handler
performs non-idempotent operations.

Malformed messages go directly to `work-items.dead-letter`. Processing failures are rejected
with requeue enabled until the queue's delivery limit is exceeded (default: 5); they then go to
the dead-letter queue. The worker uses `basic.reject`, because in RabbitMQ 4.3 `basic.nack` no
longer increments the failed-delivery counter. Dead-letter transfers use at-least-once delivery.
On shutdown, unfinished deliveries remain unacknowledged and are requeued by RabbitMQ.

The producer and worker receive all broker endpoints and automatically reconnect and restore
their topology after a connection failure. They initially wait for every configured broker
before declaring the replica sets. Applications do not buffer unconfirmed publishes in memory.

### Configuration and credentials

Shared service settings are in the `RabbitMQ` section:

| Setting | Default | Purpose |
| --- | --- | --- |
| `QueueName` | `work-items` | Main queue; dead-letter queue adds `.dead-letter` |
| `QuorumSize` | Set by AppHost: 1 or 3 | Initial replica count |
| `PrefetchCount` | 10 | Maximum unacknowledged deliveries per consumer |
| `DeliveryLimit` | 5 | Failed-delivery limit before dead lettering |

Use the same queue settings in both services. Changing declaration arguments for an existing
queue requires an explicit migration or a new queue name; changing the initial quorum size
does not resize an existing queue.

The default RabbitMQ user is `messaging`. Aspire generates and persists the password and Erlang
cookie in the AppHost's user secrets on first local run. Credentials are not stored in this repository.
The parameters are `rabbitmq-user`, `rabbitmq-password`, and `rabbitmq-erlang-cookie` under `Parameters`.
Supply stable secret values through your deployment's configuration when publishing.
Do not regenerate these values for existing broker volumes: credential rotation is an explicit
RabbitMQ administration operation, and all nodes must share the same cookie.

### Verify the cluster

Unit tests cover producer validation and confirmation handling, worker acknowledgement ordering,
rejection semantics, malformed payloads, and cancellation. The optional smoke test exercises a
running cluster and publishes a sample message:

```powershell
docker ps --format '{{.Names}} {{.Image}}'
# Replace the example names with those of the running Aspire containers.
./scripts/Test-RabbitMq.ps1 -BrokerContainer rabbitmq-1-CONTAINER -ExpectedNodes 1
./scripts/Test-RabbitMq.ps1 -BrokerContainer rabbitmq-1-CONTAINER -ExpectedNodes 3 `
    -FailoverContainer rabbitmq-2-CONTAINER
```

The failover option temporarily stops the selected RabbitMQ application, checks delivery through
the remaining two nodes, and restarts it in a `finally` block. Run it only against a test cluster.

References: [quorum queues](https://www.rabbitmq.com/docs/quorum-queues),
[RabbitMQ 4.3 delivery semantics](https://www.rabbitmq.com/blog/2026/04/23/rabbitmq-4.3-release),
[.NET publisher confirms](https://www.rabbitmq.com/tutorials/tutorial-seven-dotnet).
