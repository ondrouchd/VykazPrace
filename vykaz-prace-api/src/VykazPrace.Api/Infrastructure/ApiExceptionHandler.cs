using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace VykazPrace.Api;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, message) = exception switch
        {
            DbUpdateConcurrencyException => (409, "Záznam byl mezitím změněn. Obnovte přehled a zkuste to znovu."),
            DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } =>
                (409, "Uživatelské jméno nebo alias zákazníka už existuje."),
            BadHttpRequestException => (400, "Požadavek nemá platný formát."),
            _ => (500, "Při zpracování nastala chyba. Zkuste to znovu nebo kontaktujte administrátora.")
        };
        if (status == 500) logger.LogError(exception, "Unhandled error for {Path}", context.Request.Path);
        else logger.LogWarning("Request rejected: {Message}, path {Path}", message, context.Request.Path);
        await Results.Problem(statusCode: status, title: message,
            extensions: new Dictionary<string, object?> { ["requestId"] = context.TraceIdentifier }).ExecuteAsync(context);
        return true;
    }
}
