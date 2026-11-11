using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MyApp.Data;
using MyApp.Models;

namespace MyApp.Controllers;

/// <summary>
/// Guest booking, look-up, date changes, and cancellation, plus the staff list of
/// every reservation. Guests must supply confirmation number + email for anything
/// after booking; only staff can list reservations.
/// </summary>
[ApiController]
[Route("api/reservations")]
public class ReservationsController : ControllerBase
{
    private readonly HotelStore _hotel;

    public ReservationsController(HotelStore hotel)
    {
        _hotel = hotel;
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Guest)]
    public IActionResult Book(BookingRequest request)
    {
        var result = _hotel.Book(request.OptionKey, request.GuestName, request.GuestEmail, request.GuestPhone,
            request.Guests, request.CheckIn, request.CheckOut);
        return ToActionResult(result);
    }

    [HttpPost("lookup")]
    [EnableRateLimiting(RateLimitPolicies.Guest)]
    public IActionResult Lookup(GuestLookupRequest request)
    {
        var reservation = _hotel.FindForGuest(request.ConfirmationNumber, request.Email);
        return reservation is null
            ? NotFound(new { message = "We couldn't find a reservation with that confirmation number and email." })
            : Ok(ToGuestView(reservation));
    }

    [HttpPut("{confirmationNumber}")]
    [EnableRateLimiting(RateLimitPolicies.Guest)]
    public IActionResult ChangeDates(string confirmationNumber, ChangeDatesRequest request)
    {
        var result = _hotel.ChangeDates(confirmationNumber, request.Email, request.CheckIn, request.CheckOut);
        return ToActionResult(result);
    }

    [HttpPost("{confirmationNumber}/cancel")]
    [EnableRateLimiting(RateLimitPolicies.Guest)]
    public IActionResult Cancel(string confirmationNumber, CancelRequest request)
    {
        var result = _hotel.Cancel(confirmationNumber, request.Email);
        return ToActionResult(result);
    }

    /// <summary>Staff: every reservation, past and upcoming, with full guest details.</summary>
    [Authorize]
    [HttpGet]
    public IActionResult GetAll()
    {
        var rooms = _hotel.GetRooms().ToDictionary(r => r.Id);
        var bookedAs = _hotel.GuestFacingNames();
        var reservations = _hotel.GetReservations()
            .OrderBy(r => r.CheckIn)
            .Select(r => new
            {
                r.ConfirmationNumber,
                r.GuestName,
                r.GuestEmail,
                r.GuestPhone,
                r.Guests,
                r.RoomId,
                RoomNumber = rooms[r.RoomId].Number,
                RoomName = rooms[r.RoomId].Name,
                BookedAs = bookedAs[r.RoomId],
                r.CheckIn,
                r.CheckOut,
                r.Nights,
                r.NightlyRate,
                r.Total,
                r.Status,
                r.CreatedAtUtc,
            });
        return Ok(reservations);
    }

    private IActionResult ToActionResult(StoreResult<Reservation> result) => result.Status switch
    {
        StoreStatus.Ok => Ok(ToGuestView(result.Value!)),
        StoreStatus.NotFound => NotFound(new { message = result.Message }),
        StoreStatus.Unavailable => Conflict(new { message = result.Message }),
        _ => BadRequest(new { message = result.Message }),
    };

    /// <summary>What guests see: the type or theme they booked, never the room number.</summary>
    private object ToGuestView(Reservation r)
    {
        return new
        {
            r.ConfirmationNumber,
            r.GuestName,
            r.GuestEmail,
            r.Guests,
            RoomName = _hotel.GuestFacingName(r.RoomId),
            r.CheckIn,
            r.CheckOut,
            r.Nights,
            r.NightlyRate,
            r.Total,
            r.Status,
        };
    }
}

public record BookingRequest(
    [Required(ErrorMessage = "Please choose a room option.")] string OptionKey,
    [Required(ErrorMessage = "Please enter your full name."),
     StringLength(100, MinimumLength = 2, ErrorMessage = "Please enter your full name.")] string GuestName,
    [Required(ErrorMessage = "Please enter your email."),
     EmailAddress(ErrorMessage = "Please enter a valid email address."), StringLength(254)] string GuestEmail,
    [Phone(ErrorMessage = "Please enter a valid phone number."), StringLength(30)] string? GuestPhone,
    [Range(1, 6, ErrorMessage = "Bookings are for 1 to 6 guests.")] int Guests,
    DateOnly CheckIn,
    DateOnly CheckOut);

public record GuestLookupRequest(
    [Required(ErrorMessage = "Please enter your confirmation number.")] string ConfirmationNumber,
    [Required(ErrorMessage = "Please enter your email."), EmailAddress(ErrorMessage = "Please enter a valid email address.")] string Email);

public record ChangeDatesRequest([Required, EmailAddress] string Email, DateOnly CheckIn, DateOnly CheckOut);

public record CancelRequest([Required, EmailAddress] string Email);
