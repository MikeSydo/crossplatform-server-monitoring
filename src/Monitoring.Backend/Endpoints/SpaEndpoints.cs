namespace Monitoring.Backend.Endpoints;

public static class SpaEndpoints
{
    public static IApplicationBuilder UseSpaFallback(this WebApplication app)
    {
        return app.Use(async (context, next) =>
        {
            await next();

            if (context.Response.StatusCode == StatusCodes.Status404NotFound &&
                !context.Response.HasStarted)
            {
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    var problem = ApiProblem.Create(StatusCodes.Status404NotFound, "not_found", "The API route does not exist.");
                    await problem.ExecuteAsync(context);
                }
                else if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                {
                    var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
                    var file = env.WebRootFileProvider.GetFileInfo("index.html");
                    if (file.Exists)
                    {
                        context.Response.StatusCode = StatusCodes.Status200OK;
                        context.Response.ContentType = "text/html; charset=utf-8";
                        await context.Response.SendFileAsync(file);
                    }
                }
            }
        });
    }
}
