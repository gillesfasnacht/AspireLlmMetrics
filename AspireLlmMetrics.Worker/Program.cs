using AspireLlmMetrics.Messaging;
using AspireLlmMetrics.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMqMessaging();

builder.Services.AddSingleton<IWorkMessageHandler, LoggingMessageHandler>();
builder.Services.AddSingleton<MessageProcessor>();
builder.Services.AddHostedService<MessageWorker>();

await builder.Build().RunAsync();
