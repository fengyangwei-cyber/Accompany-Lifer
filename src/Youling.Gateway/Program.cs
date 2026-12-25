using Youling.Gateway.Host;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddYoulingGateway(builder.Configuration);
builder.Services.AddSingleton<Youling.Gateway.Providers.IModelProviderAdapter>(_ => new Youling.Gateway.Providers.DeepSeekAdapter());
var app = builder.Build();
app.MapYoulingGateway();

app.Run();

