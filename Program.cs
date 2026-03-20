using System.Text;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddOpenApi();
builder.Services.AddHttpClient(); // Add HttpClientFactory

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// The API endpoint to receive payloads from CM.com
app.MapPost("/api/whatsapp/inbound", async (HttpContext context, IHttpClientFactory httpClientFactory, IConfiguration configuration, ILogger<Program> logger) =>
{
    // Read the incoming payload
    using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
    var payload = await reader.ReadToEndAsync();

    if (string.IsNullOrEmpty(payload))
    {
        return Results.BadRequest("Payload is empty.");
    }

    // Get the configured internal server URL
    var internalUrl = configuration.GetValue<string>("ForwardingConfig:InternalServerUrl");
    if (string.IsNullOrEmpty(internalUrl))
    {
        logger.LogError("InternalServerUrl is not configured.");
        return Results.StatusCode(500);
    }

    try
    {
        var client = httpClientFactory.CreateClient();

        // Forward the payload
        var content = new StringContent(payload, Encoding.UTF8, context.Request.ContentType ?? "application/json");

        // Include headers from the original request (excluding content-length as it's set by StringContent)
        foreach (var header in context.Request.Headers)
        {
            if (!header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) &&
                !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                !header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
        }

        logger.LogInformation($"Forwarding payload to {internalUrl}");
        var response = await client.PostAsync(internalUrl, content);

        if (response.IsSuccessStatusCode)
        {
            logger.LogInformation("Successfully forwarded payload.");
            return Results.Ok(); // Standard acknowledgment for webhooks
        }
        else
        {
            logger.LogWarning($"Failed to forward payload. Status Code: {response.StatusCode}");
            // Return Ok to CM.com so they don't retry, but log the error
            return Results.Ok();
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error while forwarding payload.");
        // Still return OK so the webhook doesn't get disabled by CM.com
        return Results.Ok();
    }
})
.WithName("ReceiveWhatsAppInbound");

app.Run();
