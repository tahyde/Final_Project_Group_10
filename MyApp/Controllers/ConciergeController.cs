using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MyApp.Data;

namespace MyApp.Controllers;

/// <summary>
/// AI concierge for the guest page: answers questions about the hotel, rooms, prices,
/// amenities, and Memphis, and can check live availability. It uses Claude (Anthropic).
///
/// Safety by design:
/// - The API key stays on the server (user-secrets "Anthropic:ApiKey"); the browser never sees it.
/// - The only tool is a read-only availability check. The concierge cannot book, change, or
///   cancel anything and never sees guest data or room numbers; guests book through the
///   normal booking form, so the double-booking guard is untouched.
/// - Rate limited per IP, and history/message sizes are capped to bound cost.
/// If no API key is configured, POST /api/concierge returns 503 and the page shows the phone number.
/// </summary>
[ApiController]
[Route("api/concierge")]
public class ConciergeController : ControllerBase
{
    private const string ClaudeModel = "claude-opus-5-5";
    private const int MaxToolRounds = 4;
    private const int MaxHistoryMessages = 12;
    private const string FrontDesk = "(901) 555-0197";
    private const string Unavailable = "Our online concierge isn't available right now. Please call the front desk at " + FrontDesk + ".";

    private readonly HotelStore _hotel;
    private readonly AnthropicClient? _claude;
    private readonly ILogger<ConciergeController> _logger;

    public ConciergeController(HotelStore hotel, IServiceProvider services, ILogger<ConciergeController> logger)
    {
        _hotel = hotel;
        _claude = services.GetService<AnthropicClient>();
        _logger = logger;
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Concierge)]
    public async Task<IActionResult> Ask(ConciergeRequest request, CancellationToken cancellationToken)
    {
        if (_claude is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = Unavailable });

        var history = ToClaudeMessages(request.Messages);
        if (history is null)
        {
            return BadRequest(new { message = "Please type a question." });
        }

        try
        {
            var reply = await Converse(_claude, history, cancellationToken);
            return Ok(new { reply });
        }
        catch (Exception ex) when (ex is AnthropicException or HttpRequestException or TaskCanceledException
                                   && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Concierge request to Claude failed");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = Unavailable });
        }
    }

    /// <summary>Sends the conversation to Claude, running the availability tool until Claude gives its answer.</summary>
    private async Task<string> Converse(AnthropicClient claude, List<BetaMessageParam> messages, CancellationToken cancellationToken)
    {
        var systemPrompt = BuildSystemPrompt();

        for (var round = 0; round < MaxToolRounds; round++)
        {
            var response = await claude.Beta.Messages.Create(new MessageCreateParams
            {
                Model = ClaudeModel,
                MaxTokens = 16000,
                System = systemPrompt,
                Messages = messages,
                Tools = [AvailabilityTool],
                // Short, quick chat answers: low effort is plenty for hotel Q&A.
                OutputConfig = new() { Effort = Effort.Low },
                // If Claude declines for a policy reason, the API retries on a suitable fallback model.
                Betas = [AnthropicBeta.ServerSideFallback2026_07_01],
                Fallbacks = new Default(),
            }, cancellationToken);

            if (response.StopReason == "refusal")
            {
                return "Sorry, I can't help with that. For anything about your stay, call us at " + FrontDesk + ".";
            }

            var reply = new StringBuilder();
            List<BetaContentBlockParam> assistantContent = [];
            List<BetaContentBlockParam> toolResults = [];
            foreach (var block in response.Content)
            {
                if (block.TryPickText(out BetaTextBlock? text))
                {
                    reply.Append(text.Text);
                    assistantContent.Add(new BetaTextBlockParam { Text = text.Text });
                }
                else if (block.TryPickThinking(out BetaThinkingBlock? thinking))
                {
                    // Echo thinking back unchanged (signature included) during the tool loop.
                    assistantContent.Add(new BetaThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature });
                }
                else if (block.TryPickRedactedThinking(out BetaRedactedThinkingBlock? redacted))
                {
                    assistantContent.Add(new BetaRedactedThinkingBlockParam { Data = redacted.Data });
                }
                else if (block.TryPickFallback(out BetaFallbackBlock? fallback))
                {
                    // Marks a switch to the fallback model; must be echoed where it appeared.
                    assistantContent.Add(new BetaFallbackBlockParam
                    {
                        From = new() { Model = fallback.From.Model },
                        To = new() { Model = fallback.To.Model },
                    });
                }
                else if (block.TryPickToolUse(out BetaToolUseBlock? toolUse))
                {
                    assistantContent.Add(new BetaToolUseBlockParam { ID = toolUse.ID, Name = toolUse.Name, Input = toolUse.Input });
                    var (result, isError) = RunTool(toolUse.Name, toolUse.Input);
                    toolResults.Add(new BetaToolResultBlockParam { ToolUseID = toolUse.ID, Content = result, IsError = isError });
                }
            }

            if (response.StopReason != "tool_use" || toolResults.Count == 0)
            {
                var answer = reply.ToString().Trim();
                return answer.Length > 0 ? answer : "Sorry, I didn't catch that. Could you rephrase your question?";
            }

            messages.Add(new BetaAssistantMessageParam { Content = assistantContent });
            messages.Add(new BetaUserMessageParam { Content = toolResults });
        }

        return "Sorry, I'm having trouble checking that right now. Please try the booking form at the top of the page or call " + FrontDesk + ".";
    }

    // ===== The availability tool =====

    private static readonly BetaTool AvailabilityTool = new()
    {
        Name = "check_availability",
        Description =
            "Checks which room options are free for a stay at Ernestine House, using the live booking system. " +
            "Call this whenever a guest asks whether rooms are available, sold out, or bookable for any dates. " +
            "Returns every option with its nightly price and status. check_out is the departure day " +
            "(a one-night stay on 2026-12-05 is check_in 2026-12-05, check_out 2026-12-06).",
        InputSchema = new()
        {
            Properties = new Dictionary<string, JsonElement>
            {
                ["check_in"] = JsonSerializer.SerializeToElement(new { type = "string", description = "Arrival date, YYYY-MM-DD" }),
                ["check_out"] = JsonSerializer.SerializeToElement(new { type = "string", description = "Departure date, YYYY-MM-DD" }),
            },
            Required = ["check_in", "check_out"],
        },
    };

    private (string Result, bool IsError) RunTool(string name, IReadOnlyDictionary<string, JsonElement> input)
    {
        if (name != AvailabilityTool.Name) return ($"Unknown tool: {name}", true);

        if (!TryReadDate(input, "check_in", out var checkIn) || !TryReadDate(input, "check_out", out var checkOut))
        {
            return ("check_in and check_out must be dates in YYYY-MM-DD format.", true);
        }
        if (checkIn < HotelStore.Today()) return ("check_in is in the past.", true);
        if (checkOut <= checkIn) return ("check_out must be after check_in.", true);
        if (checkOut.DayNumber - checkIn.DayNumber > HotelStore.MaxNights)
        {
            return ($"Online bookings are limited to {HotelStore.MaxNights} nights; longer stays must call {FrontDesk}.", true);
        }

        // Same statuses and badges the guest page shows; never room numbers.
        var options = _hotel.GetAvailability(checkIn, checkOut).Select(entry => new
        {
            option = entry.Option.Name,
            price_per_night = entry.Option.PricePerNight,
            status = entry.AvailableRooms switch
            {
                0 when entry.Option.Rooms.All(r => r.OutOfService) => "unavailable",
                0 => "reserved (sold out for these dates)",
                _ when entry.Option.IsIndividualRoom => "available (limited availability)",
                1 => "available (only 1 left)",
                var n => $"available ({n} rooms free)",
            },
        });
        return (JsonSerializer.Serialize(new { check_in = checkIn, check_out = checkOut, options }), false);
    }

    private static bool TryReadDate(IReadOnlyDictionary<string, JsonElement> input, string key, out DateOnly date)
    {
        date = default;
        return input.TryGetValue(key, out var value)
               && value.ValueKind == JsonValueKind.String
               && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    // ===== Prompt =====

    /// <summary>
    /// Hotel facts for Claude. Room options and prices come from the database, so when staff change
    /// a price in the portal the concierge quotes the new one immediately.
    /// </summary>
    private string BuildSystemPrompt()
    {
        var today = HotelStore.Today();
        var rooms = new StringBuilder();
        foreach (var option in _hotel.GetBookableOptions())
        {
            rooms.AppendLine($"- {option.Name}: ${option.PricePerNight:0.##} per night. {option.Description}");
        }

        return $"""
            You are the online concierge for Ernestine House, chatting with guests on the hotel's website.

            Today is {today:dddd, MMMM d, yyyy} (Memphis time).

            <hotel>
            Ernestine House is a 14-room boutique hotel a few blocks off Beale Street in Memphis. It leans hard into
            Memphis's soul and blues heritage: live music in the lobby Thursday nights, and decor and room touches that
            nod to that history.
            Address: 197 Beale St, Memphis, TN 38103. Phone: {FrontDesk}. Email: info@ernestinehouse.com.
            Check-in from 3:00 PM. Check-out by 10:00 AM.

            Room options guests can book (current prices):
            {rooms}
            Standard Rooms and Suites are booked by type; the specific room is assigned at check-in. Each themed room
            (GloRilla, Elvis, Justin Timberlake) is booked individually because each is a different experience.

            Amenities:
            - Live music in the lobby every Thursday night.
            - Complimentary breakfast: continental on weekdays; on weekends the "Beale Street Breakfast" with
              BBQ-spiced grits and coffee from local roasters.
            - Late checkout on festival weekends, such as the Mempho Music Festival. Exact dates and times aren't
              published yet; guests should call the front desk to arrange it.
            </hotel>

            How to help:
            - Answer questions about the hotel, rooms, prices, amenities, policies, and visiting Memphis and Beale Street.
              For other topics, say briefly that you can only help with the hotel and Memphis visits.
            - For any question about whether rooms are free on certain dates, call check_availability and answer from
              its result; never guess availability. Turn phrases like "this weekend" or "next Friday" into exact dates
              using today's date, and mention the dates you checked. If the guest gives no dates, ask for them.
            - You can't make, change, or cancel bookings, and you can't see existing reservations. To book, guests use
              the booking form at the top of this page (choose dates, search, then press Book on a room). To view,
              change, or cancel a booking, they use the "My Reservation" section with their confirmation number and
              email. For anything else, they can call {FrontDesk} or email info@ernestinehouse.com.
            - Only state facts given above or returned by the tool. If something isn't covered here (for example
              parking, pets, accessibility, or taxes), say you're not sure and suggest calling the front desk, rather
              than guessing.
            - Never mention room numbers.
            - Keep replies short and friendly: usually one to three sentences. Write plain text without markdown,
              because the chat window shows text exactly as written.
            """;
    }

    /// <summary>
    /// Converts the browser's chat history to Claude messages: keeps the most recent turns, starts with a guest
    /// message, and requires roles to alternate and end with the guest. Returns null if the history is unusable.
    /// </summary>
    private static List<BetaMessageParam>? ToClaudeMessages(List<ConciergeMessage> history)
    {
        var recent = history.TakeLast(MaxHistoryMessages).SkipWhile(m => m.Role != "user").ToList();
        if (recent.Count == 0 || recent[^1].Role != "user") return null;

        var messages = new List<BetaMessageParam>();
        for (var i = 0; i < recent.Count; i++)
        {
            var expected = i % 2 == 0 ? "user" : "assistant";
            var text = recent[i].Text.Trim();
            if (recent[i].Role != expected || text.Length == 0) return null;
            messages.Add(expected == "user"
                ? new BetaUserMessageParam { Content = text }
                : new BetaAssistantMessageParam { Content = text });
        }
        return messages;
    }
}

public record ConciergeMessage(
    [Required, RegularExpression("^(user|assistant)$")] string Role,
    [Required, StringLength(2000)] string Text);

public record ConciergeRequest(
    [Required, MinLength(1), MaxLength(40)] List<ConciergeMessage> Messages);
