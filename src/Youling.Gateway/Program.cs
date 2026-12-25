using Youling.Gateway.Host;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddYoulingGateway(builder.Configuration);
if (builder.Configuration["LocalDialogue:Endpoint"] is { } endpoint)
{
    builder.Services.AddSingleton<Youling.Gateway.Providers.IModelProviderAdapter>(
        new Youling.Gateway.Providers.LocalChatAdapter(new Uri(endpoint),
            builder.Configuration["LocalDialogue:Key"]));
}
var app = builder.Build();
app.MapYoulingGateway();

app.Run();

