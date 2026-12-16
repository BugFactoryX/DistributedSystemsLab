namespace DistributedSystemsLab.Transport;

public static class ApplicationTls
{
    public static void RequireApplicationTls(this IApplicationBuilder app)
    {
        app.Use(async (context, next) =>
        {
            if (!context.Request.IsHttps && !context.Request.Path.StartsWithSegments("/health"))
            {
                context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
                return;
            }

            await next(context);
        });
    }
}
