var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new
{
    service = "youling-gateway",
    status = "scaffold",
    modelRouting = "not-configured"
}));

app.Run();

