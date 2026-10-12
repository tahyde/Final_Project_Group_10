namespace MyApp.Models;

/// <summary>A category of room with one shared nightly price (Standard, Suite, Themed).</summary>
public record RoomType(string Key, string Name, string Description, decimal PricePerNight);

/// <summary>One of the 14 physical rooms. Staff can edit Name/Description/OutOfService.</summary>
public record Room(int Id, string Number, string Name, string TypeKey, string Description, bool OutOfService);

/// <summary>
/// What a guest actually books. Interchangeable rooms (Standard, Suite) are one option per
/// type; staff assign the room number at check-in. Each themed room is its own option because
/// each theme is a different experience. Rooms are ordered by room number, so the first free
/// one is the one assigned.
/// </summary>
public record BookableOption(
    string Key,
    string Name,
    string TypeKey,
    string Description,
    decimal PricePerNight,
    bool IsIndividualRoom,
    IReadOnlyList<Room> Rooms);

public enum ReservationStatus
{
    Confirmed,
    Cancelled,
}

/// <summary>
/// A guest booking. CheckOut is exclusive: a stay from the 10th to the 12th occupies
/// the nights of the 10th and 11th, so another guest can check in on the 12th
/// (check-out 10am, check-in 3pm).
/// </summary>
public record Reservation(
    string ConfirmationNumber,
    int RoomId,
    string GuestName,
    string GuestEmail,
    string? GuestPhone,
    int Guests,
    DateOnly CheckIn,
    DateOnly CheckOut,
    decimal NightlyRate,
    decimal Total,
    ReservationStatus Status,
    DateTime CreatedAtUtc)
{
    public int Nights => CheckOut.DayNumber - CheckIn.DayNumber;

    public bool Overlaps(DateOnly checkIn, DateOnly checkOut) =>
        Status == ReservationStatus.Confirmed && CheckIn < checkOut && checkIn < CheckOut;
}

public enum StoreStatus
{
    Ok,
    NotFound,
    Unavailable,
    Invalid,
}

public record StoreResult<T>(StoreStatus Status, T? Value = default, string? Message = null);
