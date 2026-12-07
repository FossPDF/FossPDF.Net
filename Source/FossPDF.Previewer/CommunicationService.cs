using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace FossPDF.Previewer;

class CommunicationService
{
    public static CommunicationService Instance { get; } = new ();
    
    public event Action<ICollection<PreviewPage>>? OnDocumentRefreshed;

    private WebApplication? Application { get; set; }

    private readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private CommunicationService()
    {
        
    }
    
    public Task Start(int port)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddLogging(x => x.ClearProviders());
        builder.WebHost.UseKestrel(options => options.Limits.MaxRequestBodySize = null);
        Application = builder.Build();

        Application.Use(async (context, next) =>
        {
            if (!IsRequestFromLocalClient(context.Request, port))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next();
        });

        Application.MapGet("ping", HandlePing);
        Application.MapGet("version", HandleVersion);
        Application.MapPost("update/preview", HandleUpdatePreview);
            
        return Application.RunAsync($"http://localhost:{port}/");
    }

    public async Task Stop()
    {
        await Application.StopAsync();
        await Application.DisposeAsync();
    }

    /// <summary>
    /// The previewer only talks to the FossPDF library on this machine. Web pages open in a browser
    /// can also reach localhost, so reject anything that looks like a browser request:
    /// - a browser always sends an Origin header with cross-origin POSTs;
    /// - the Host header must name the loopback address (blocks DNS rebinding);
    /// - updates must carry a custom header, which a page cannot send cross-origin
    ///   without a CORS preflight, and this server never allows one.
    /// </summary>
    private static bool IsRequestFromLocalClient(HttpRequest request, int port)
    {
        if (request.Headers.ContainsKey("Origin"))
            return false;

        var host = request.Host;
        var isLoopbackHost = host.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";

        if (!isLoopbackHost || (host.Port.HasValue && host.Port != port))
            return false;

        if (HttpMethods.IsPost(request.Method) &&
            request.Headers[PreviewerProtocol.ClientHeaderName] != PreviewerProtocol.ClientHeaderValue)
            return false;

        return true;
    }

    private async Task<IResult> HandlePing()
    {
        return OnDocumentRefreshed == null 
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable) 
            : Results.Ok();
    }
    
    private async Task<IResult> HandleVersion()
    {
        return Results.Json(GetType().Assembly.GetName().Version);
    }
    
    private async Task<IResult> HandleUpdatePreview(HttpRequest request)
    {
        var form = await request.ReadFormAsync();
        var commandJson = form["command"].ToString();

        if (string.IsNullOrEmpty(commandJson))
            return Results.BadRequest();

        var command = JsonSerializer.Deserialize<DocumentSnapshot>(commandJson, JsonSerializerOptions);

        if (command?.Pages == null || command.Pages.Any(page => form.Files[page.Id] == null))
            return Results.BadRequest();

        var pages = command
            .Pages
            .Select(page =>
            {
                using var stream = form.Files[page.Id]!.OpenReadStream();
                var picture = SKPicture.Deserialize(stream);
                        
                return new PreviewPage(picture, page.Width, page.Height);
            })
            .ToList();

        var onDocumentRefreshed = OnDocumentRefreshed;

        if (onDocumentRefreshed != null)
            Task.Run(() => onDocumentRefreshed(pages));

        return Results.Ok();
    }
}
