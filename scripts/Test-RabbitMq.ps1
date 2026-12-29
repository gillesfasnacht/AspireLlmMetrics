param(
    [Parameter(Mandatory)] [string] $BrokerContainer,
    [ValidateSet(1, 3)] [int] $ExpectedNodes = 1,
    [string] $ApiBaseUrl = 'http://localhost:5260',
    [string] $FailoverContainer
)

$ErrorActionPreference = 'Stop'

function Read-Cluster {
    $json = docker exec $BrokerContainer rabbitmqctl cluster_status --formatter json
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read RabbitMQ cluster status.' }
    return ($json -join "`n" | ConvertFrom-Json)
}

function Read-Queues {
    $json = docker exec $BrokerContainer rabbitmqctl list_queues name type members consumers messages --formatter json
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read RabbitMQ queues.' }
    return @($json -join "`n" | ConvertFrom-Json)
}

function Assert-Delivery {
    $id = [guid]::NewGuid().ToString()
    $body = @{ content = 'RabbitMQ smoke test'; messageId = $id } | ConvertTo-Json
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
        try {
            $response = Invoke-WebRequest "$ApiBaseUrl/messages" -Method Post -ContentType 'application/json' -Body $body -TimeoutSec 17
            if ($response.StatusCode -ne 202) { throw "Unexpected status: $($response.StatusCode)" }
            break
        }
        catch {
            if ([DateTime]::UtcNow -ge $deadline) { throw }
            Start-Sleep -Seconds 2
        }
    } while ($true)

    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $queue = Read-Queues | Where-Object name -eq 'work-items'
        if ($queue.consumers -gt 0 -and $queue.messages -eq 0) {
            Write-Output "PASS: message $id confirmed and consumed."
            return
        }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Worker did not drain the queue before the deadline.'
}

$cluster = Read-Cluster
if ($cluster.running_nodes.Count -ne $ExpectedNodes) { throw "Expected $ExpectedNodes running brokers." }
foreach ($name in @('work-items', 'work-items.dead-letter')) {
    $queue = Read-Queues | Where-Object name -eq $name
    if ($queue.type -ne 'quorum' -or $queue.members.Count -ne $ExpectedNodes) {
        throw "$name does not have the expected quorum replica set."
    }
}
Write-Output "PASS: $ExpectedNodes running brokers and matching quorum replicas."
Assert-Delivery

if ($FailoverContainer) {
    if ($ExpectedNodes -ne 3 -or $FailoverContainer -eq $BrokerContainer) {
        throw 'Failover requires three nodes and a different broker for status checks.'
    }
    $hostname = docker inspect --format '{{.Config.Hostname}}' $FailoverContainer
    if ($LASTEXITCODE -ne 0 -or "rabbit@$hostname" -notin $cluster.running_nodes) {
        throw 'The failover target is not a member of the verified cluster.'
    }
    try {
        docker exec $FailoverContainer rabbitmqctl stop_app
        if ($LASTEXITCODE -ne 0) { throw 'Failed to stop the selected RabbitMQ node.' }
        if ((Read-Cluster).running_nodes.Count -ne 2) { throw 'Expected exactly two remaining brokers.' }
        Assert-Delivery
        Write-Output 'PASS: publishing and consumption continue with one broker down.'
    }
    finally {
        docker exec $FailoverContainer rabbitmqctl start_app
        if ($LASTEXITCODE -ne 0) { throw "Restart $FailoverContainer manually; start_app failed." }
    }
    if ((Read-Cluster).running_nodes.Count -ne 3) { throw 'The third broker did not rejoin.' }
    Write-Output 'PASS: the stopped broker rejoined the cluster.'
}
