using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BloodLink.Api.Core.CoreEndpoints;

namespace BloodLink.Api.Core;

internal sealed partial class GeminiGuidance(HttpClient http, IConfiguration configuration, ILogger<GeminiGuidance> logger)
{
    internal const string DefaultModel = "gemini-3.8-flash";

    private static readonly IReadOnlyDictionary<string, GuidanceChoice[]> Topics =
        new Dictionary<string, GuidanceChoice[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["DonorEligibility"] =
            [
                new("ContactBloodBank", "Ask the hospital or blood bank about screening before travelling. Their staff make the eligibility and crossmatching decisions."),
                new("UpdateDonorProfile", "Keep your availability and last donation date current. The hospital or blood bank confirms whether you can donate.")
            ],
            ["NoDonorResponse"] =
            [
                new("ContactHospital", "Contact the treating hospital or its blood bank for help arranging blood. Keep the BloodLink request updated."),
                new("CheckVerification", "Check your request status. Once verified, you can invite eligible matches and view their responses.")
            ],
            ["RequestTracking"] =
            [
                new("OpenTracker", "Open your request tracker to see verification, invitations, active pledges and confirmed units."),
                new("RecordExternal", "If blood is arranged outside BloodLink, update the externally arranged units from the tracker.")
            ],
            ["DonationConfirmation"] =
            [
                new("WaitForCompletion", "Confirm a donation only after the collection hospital has confirmed that it took place."),
                new("ReviewPledge", "An accepted pledge reserves a unit. The donation appears in history after an authorized confirmation.")
            ]
        };

    internal async Task<GuidanceResult?> GuideAsync(string? topic, CancellationToken ct)
    {
        if (topic is null || !Topics.TryGetValue(topic, out var choices))
            return null;

        var listed = string.Join(", ", choices.Select(choice => choice.Code));
        var code = await ChooseAsync($"Select one BloodLink workflow guidance code for the topic {topic}. Available codes: {listed}.",
            choices.Select(choice => choice.Code).ToArray(), ct);
        var chosen = choices.FirstOrDefault(choice => choice.Code == code);
        return new GuidanceResult((chosen ?? choices[0]).Text, chosen is null ? "Rules" : "Gemini");
    }

    internal async Task<TriageResult> TriageAsync(RequestUrgency reported, short units, TimeSpan remaining, CancellationToken ct)
    {
        var fallback = reported == RequestUrgency.Critical || remaining <= TimeSpan.FromHours(2) ? RequestUrgency.Critical
            : reported == RequestUrgency.Urgent || remaining <= TimeSpan.FromHours(12) || units >= 4 ? RequestUrgency.Urgent
            : RequestUrgency.Normal;
        if (remaining <= TimeSpan.Zero)
            return new TriageResult(fallback.ToString(), "Rules");

        var bucket = remaining <= TimeSpan.FromHours(2) ? "within two hours"
            : remaining <= TimeSpan.FromHours(12) ? "within twelve hours" : "more than twelve hours";
        var code = await ChooseAsync(
            $"Suggest administrative review priority only. Reported priority: {reported}. Deadline: {bucket}. Requested units: {units.ToString(CultureInfo.InvariantCulture)}.",
            Enum.GetNames<RequestUrgency>(), ct);
        return Enum.TryParse<RequestUrgency>(code, out var suggested) && suggested >= fallback
            ? new TriageResult(suggested.ToString(), "Gemini")
            : new TriageResult(fallback.ToString(), "Rules");
    }

    private async Task<string?> ChooseAsync(string prompt, string[] allowed, CancellationToken ct)
    {
        var key = configuration["Gemini:ApiKey"];
        var model = configuration["Gemini:Model"] ?? DefaultModel;
        if (string.IsNullOrWhiteSpace(key) || key.Any(character => character is < '!' or > '~') ||
            !ModelName().IsMatch(model))
            return null;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeoutSeconds = Math.Clamp(configuration.GetValue("Gemini:TimeoutSeconds", 8), 1, 12);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"v1beta/models/{model}:generateContent");
        request.Headers.Add("x-goog-api-key", key);
        request.Content = JsonContent.Create(new
        {
            systemInstruction = new { parts = new[] { new { text = "Return one allowed BloodLink code. Give no diagnosis, medical advice, eligibility decision or approval." } } },
            contents = new[] { new { parts = new[] { new { text = prompt } } } },
            generationConfig = new Dictionary<string, object>
            {
                ["responseMimeType"] = "application/json",
                ["maxOutputTokens"] = 512,
                ["responseJsonSchema"] = new
                {
                    type = "object", required = new[] { "code" }, additionalProperties = false,
                    properties = new { code = new { type = "string", @enum = allowed } }
                },
                ["thinkingConfig"] = new { thinkingLevel = "LOW" }
            }
        });

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogInformation("Gemini returned HTTP {Status}; using rule-based guidance.", (int)response.StatusCode);
                return null;
            }
            await using var body = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: deadline.Token);
            if (json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("candidates", out var candidates) ||
                candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0 ||
                !candidates[0].TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var part in parts.EnumerateArray())
            {
                if ((part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True) ||
                    !part.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
                    continue;
                var encoded = text.GetString();
                if (encoded is null || encoded.Length > 512)
                    continue;
                using var answer = JsonDocument.Parse(encoded);
                if (answer.RootElement.ValueKind == JsonValueKind.Object &&
                    answer.RootElement.TryGetProperty("code", out var choice) && choice.ValueKind == JsonValueKind.String &&
                    choice.GetString() is { } code && allowed.Contains(code, StringComparer.Ordinal))
                    return code;
            }
        }
        catch (Exception error) when (!ct.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or System.IO.IOException)
        {
            logger.LogInformation("Gemini guidance failed with {ErrorType}; using rules.", error.GetType().Name);
        }
        return null;
    }

    [GeneratedRegex(@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,79}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ModelName();

    private sealed record GuidanceChoice(string Code, string Text);
    internal sealed record GuidanceResult(string Guidance, string Source);
    internal sealed record TriageResult(string SuggestedPriority, string Source);
}

internal static class GuidanceEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/ai/guidance", Guide).RequireRateLimiting("guidance");
        api.MapPost("/requests/{requestId:long}/triage", Triage).RequireRateLimiting("guidance");
    }

    private static async Task<IResult> Guide(GuidanceInput input, GeminiGuidance guidance, CancellationToken ct)
    {
        var result = await guidance.GuideAsync(input.Topic?.Trim(), ct);
        return result is null ? Results.BadRequest() : Results.Ok(result);
    }

    private static async Task<IResult> Triage(long requestId, ClaimsPrincipal actor, BloodLinkDbContext db,
        GeminiGuidance guidance, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        var isAdmin = actor.IsInRole("Admin");
        var hospitals = OperationsEndpoints.Assignments(db, id);
        var request = await db.BloodRequests.AsNoTracking().Where(row =>
                row.Id == requestId && (row.RequesterId == id || isAdmin || hospitals.Contains(row.HospitalId)))
            .Select(row => new { row.Urgency, row.UnitsRequested, row.RequiredByUtc }).SingleOrDefaultAsync(ct);
        if (request is null)
            return Results.NotFound();
        return Results.Ok(await guidance.TriageAsync(request.Urgency, request.UnitsRequested,
            request.RequiredByUtc - clock.GetUtcNow().UtcDateTime, ct));
    }

    internal sealed record GuidanceInput(string? Topic);
}
