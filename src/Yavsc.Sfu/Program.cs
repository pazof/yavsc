using Yavsc.Sfu;

var builder = WebApplication.CreateBuilder(args);
var allowedOrigins = builder.Configuration
    .GetSection($"{SfuOptions.SectionName}:AllowedOrigins").Get<string[]>() ?? [];
var configuredOptions = builder.Configuration
    .GetSection(SfuOptions.SectionName)
    .Get<SfuOptions>() ?? new();
var configurationFailures = configuredOptions.GetValidationFailures();
if (configurationFailures.Count > 0)
{
    Console.Error.WriteLine("Yavsc.Sfu configuration is invalid:");
    foreach (var failure in configurationFailures)
        Console.Error.WriteLine($" - {failure}");
    Environment.ExitCode = 1;
    return;
}

builder.Services
    .AddOptions<SfuOptions>()
    .Bind(builder.Configuration.GetSection(SfuOptions.SectionName))
    .Validate(options => options.SharedSecret is { Length: >= 32 },
        "Sfu:SharedSecret must contain at least 32 characters; set Sfu__SharedSecret (launch input 'yavscSfuSecret').")
    .Validate(options => options.MaxRooms is > 0 and <= 10000,
        "Sfu:MaxRooms must be between 1 and 10000.")
    .Validate(options => options.MaxParticipantsPerRoom is >= 3 and <= 16,
        "Sfu:MaxParticipantsPerRoom must be between 3 and 16.")
    .Validate(options => options.SessionTimeoutSeconds is >= 60 and <= 86400,
        "Sfu:SessionTimeoutSeconds must be between 60 and 86400.")
    .Validate(options => options.IcePortStart > 0 && options.IcePortEnd <= 65535 &&
            options.IcePortStart % 2 == 0 && options.IcePortEnd - options.IcePortStart >= 2,
        "Sfu ICE ports must be a valid even UDP range.")
    .ValidateOnStart();

builder.Services.AddSingleton<SfuTokenValidator>();
builder.Services.AddSingleton<SfuRoomRegistry>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("PostIt", policy =>
    {
        if (allowedOrigins.Length > 0)
            policy.WithOrigins(allowedOrigins);
        policy.AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Location");
    });
});

var app = builder.Build();
app.UseCors("PostIt");

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGet("/readyz", (SfuRoomRegistry rooms) =>
    Results.Ok(new { status = "ready", rooms = rooms.RoomCount, participants = rooms.ParticipantCount }));

app.MapPost("/whip/{roomId}", HandleWhipAsync);
app.MapPost("/whep/{roomId}", HandleWhepAsync);
app.MapDelete("/whip/{roomId}/{resourceId}", HandleDeleteWhipAsync);
app.MapDelete("/whep/{roomId}/{resourceId}", HandleDeleteWhepAsync);

app.Run();

static async Task<IResult> HandleWhipAsync(
    string roomId, HttpRequest request, SfuTokenValidator tokens, SfuRoomRegistry rooms,
    CancellationToken cancellationToken)
{
    if (!tokens.TryRead(request, roomId, "publish-audio", out var participant))
        return Results.Unauthorized();
    var offer = await ReadOfferAsync(request, cancellationToken);
    if (offer is null) return Results.BadRequest(new { error = "A bounded SDP offer is required." });
    try
    {
        var session = await rooms.PublishAsync(roomId, participant, offer, cancellationToken);
        request.HttpContext.Response.Headers.Location = $"/whip/{Uri.EscapeDataString(roomId)}/{session.Id}";
        return Results.Text(session.Answer, "application/sdp", statusCode: StatusCodes.Status201Created);
    }
    catch (SfuLimitException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (SfuConflictException)
    {
        return Results.Conflict();
    }
}

static async Task<IResult> HandleWhepAsync(
    string roomId, HttpRequest request, SfuTokenValidator tokens, SfuRoomRegistry rooms,
    CancellationToken cancellationToken)
{
    if (!tokens.TryRead(request, roomId, "subscribe-audio", out var participant))
        return Results.Unauthorized();
    var offer = await ReadOfferAsync(request, cancellationToken);
    if (offer is null) return Results.BadRequest(new { error = "A bounded SDP offer is required." });
    try
    {
        var session = await rooms.SubscribeAsync(roomId, participant, offer, cancellationToken);
        request.HttpContext.Response.Headers.Location = $"/whep/{Uri.EscapeDataString(roomId)}/{session.Id}";
        return Results.Text(session.Answer, "application/sdp", statusCode: StatusCodes.Status201Created);
    }
    catch (SfuLimitException)
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch (SfuConflictException)
    {
        return Results.Conflict();
    }
}

static Task<IResult> HandleDeleteWhipAsync(
    string roomId, string resourceId, HttpRequest request, SfuTokenValidator tokens, SfuRoomRegistry rooms) =>
    DeleteAsync(roomId, resourceId, request, tokens, rooms, publish: true);

static Task<IResult> HandleDeleteWhepAsync(
    string roomId, string resourceId, HttpRequest request, SfuTokenValidator tokens, SfuRoomRegistry rooms) =>
    DeleteAsync(roomId, resourceId, request, tokens, rooms, publish: false);

static Task<IResult> DeleteAsync(
    string roomId, string resourceId, HttpRequest request, SfuTokenValidator tokens,
    SfuRoomRegistry rooms, bool publish)
{
    if (!tokens.TryRead(request, roomId, publish ? "publish-audio" : "subscribe-audio",
            out var participant))
        return Task.FromResult<IResult>(Results.Unauthorized());
    var removed = publish
        ? rooms.RemovePublisher(roomId, resourceId, participant)
        : rooms.RemoveSubscriber(roomId, resourceId, participant);
    return Task.FromResult<IResult>(removed ? Results.NoContent() : Results.NotFound());
}

static async Task<string?> ReadOfferAsync(HttpRequest request, CancellationToken cancellationToken)
{
    if (request.ContentLength is > SfuConstants.MaximumSdpBytes ||
        request.ContentType?.StartsWith("application/sdp", StringComparison.OrdinalIgnoreCase) != true)
        return null;
    using var reader = new StreamReader(request.Body);
    var builder = new System.Text.StringBuilder();
    var buffer = new char[4096];
    while (true)
    {
        var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
        if (read == 0) break;
        builder.Append(buffer, 0, read);
        if (System.Text.Encoding.UTF8.GetByteCount(builder.ToString()) >
            SfuConstants.MaximumSdpBytes)
            return null;
    }
    var offer = builder.ToString();
    return string.IsNullOrWhiteSpace(offer) ? null : offer;
}

public partial class Program;
