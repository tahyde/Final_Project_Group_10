using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyApp.Data;
using MyApp.Models;

namespace MyApp.Controllers;

/// <summary>
/// Guest availability, room types (pricing), and the staff room tools.
/// GET /api/availability and GET /api/room-types are public; everything else is staff-only.
/// Guests never see room numbers; staff assign/announce those at check-in.
/// </summary>
[ApiController]
[Route("api")]
public class RoomsController : ControllerBase
{
    private readonly HotelStore _hotel;

    public RoomsController(HotelStore hotel)
    {
        _hotel = hotel;
    }

    /// <summary>
    /// Public: the bookable options (Standard, Suite, each themed room) for the given dates,
    /// with how many rooms are free. No room numbers or ids are exposed.
    /// </summary>
    [HttpGet("availability")]
    public IActionResult GetAvailability([FromQuery] DateOnly? checkIn, [FromQuery] DateOnly? checkOut)
    {
        var start = checkIn ?? HotelStore.Today();
        var end = checkOut ?? start.AddDays(1);
        if (end <= start)
        {
            return BadRequest(new { message = "Check-out must be after check-in." });
        }

        var options = _hotel.GetAvailability(start, end).Select(entry => new
        {
            entry.Option.Key,
            entry.Option.Name,
            entry.Option.TypeKey,
            entry.Option.Description,
            entry.Option.PricePerNight,
            entry.Option.IsIndividualRoom,
            entry.AvailableRooms,
            // "unavailable" = every room in the option is out of service; "reserved" = all booked.
            Status = entry.AvailableRooms > 0 ? "available"
                : entry.Option.Rooms.All(r => r.OutOfService) ? "unavailable"
                : "reserved",
        });

        return Ok(new { checkIn = start, checkOut = end, options });
    }

    [HttpGet("room-types")]
    public IActionResult GetRoomTypes() => Ok(_hotel.GetRoomTypes());

    [Authorize]
    [HttpPut("room-types/{key}")]
    public IActionResult UpdateRoomType(string key, UpdateRoomTypeRequest request)
    {
        var result = _hotel.UpdateRoomType(key, request.Description ?? string.Empty, request.PricePerNight);
        return result.Status == StoreStatus.Ok ? Ok(result.Value) : NotFound(new { message = result.Message });
    }

    [Authorize]
    [HttpPut("rooms/{id:int}")]
    public IActionResult UpdateRoom(int id, UpdateRoomRequest request)
    {
        var result = _hotel.UpdateRoom(id, request.Name, request.Description ?? string.Empty, request.OutOfService);
        return result.Status == StoreStatus.Ok ? Ok(result.Value) : NotFound(new { message = result.Message });
    }

    /// <summary>Staff: occupied / vacant / out-of-service for all 14 rooms tonight.</summary>
    [Authorize]
    [HttpGet("rooms/status")]
    public IActionResult GetRoomStatus()
    {
        var today = HotelStore.Today();
        var types = _hotel.GetRoomTypes().ToDictionary(t => t.Key);
        var tonight = _hotel.GetReservations().Where(r => r.Overlaps(today, today.AddDays(1))).ToList();

        var rooms = _hotel.GetRooms().Select(room =>
        {
            var stay = tonight.FirstOrDefault(r => r.RoomId == room.Id);
            return new
            {
                room.Id,
                room.Number,
                room.Name,
                room.TypeKey,
                TypeName = types[room.TypeKey].Name,
                room.Description,
                room.OutOfService,
                Status = room.OutOfService ? "out-of-service" : stay is not null ? "occupied" : "vacant",
                CurrentGuest = stay?.GuestName,
                CurrentConfirmation = stay?.ConfirmationNumber,
                CurrentCheckOut = stay?.CheckOut,
            };
        });

        return Ok(new { date = today, rooms });
    }
}

public record UpdateRoomTypeRequest(
    [StringLength(300)] string? Description,
    [Range(1, 10000, ErrorMessage = "Price must be between $1 and $10,000.")] decimal PricePerNight);

public record UpdateRoomRequest(
    [Required, StringLength(80, MinimumLength = 1)] string Name,
    [StringLength(300)] string? Description,
    bool OutOfService);
