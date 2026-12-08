await ProcessorApp.Build(args).RunAsync();

public static class ProcessorApp
{
    public static WebApplication Build(string[] args)
    {
        var app = WebApplication.CreateBuilder(args).Build();
        app.MapGet("/payments", () => Results.Stream(
            typeof(ProcessorApp).Assembly.GetManifestResourceStream("ProcessorSnapshot.json")!,
            contentType: "application/json"));
        return app;
    }
}
