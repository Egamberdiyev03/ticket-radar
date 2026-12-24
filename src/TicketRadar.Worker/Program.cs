using TicketRadar.Infrastructure;
using TicketRadar.Worker;

var builder = Host.CreateApplicationBuilder(args);

// The migrator is registered first, so the schema is ready before the workers start.
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddBot(builder.Configuration);

await builder.Build().RunAsync();
