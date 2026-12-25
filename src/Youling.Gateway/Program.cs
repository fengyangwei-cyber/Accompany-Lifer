using Youling.Gateway.Host;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddYoulingGateway(builder.Configuration);
var app = builder.Build();
app.MapYoulingGateway();

app.Run();

