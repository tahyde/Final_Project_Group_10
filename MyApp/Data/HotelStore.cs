using System.Security.Cryptography;
using MyApp.Models;

namespace MyApp.Data;

/// <summary>
/// Rooms, prices, and reservations for all 14 rooms.
/// TEMPORARY: kept in memory and saved to a JSON file (see JsonDataFile) so they
/// survive restarts. Replace with SQL queries once the database is connected
/// (see CLAUDE.md "Planned architecture"); controllers only talk to this class,
/// so they shouldn't need to change.
///
/// DOUBLE-BOOKING GUARD: every method that checks availability and then writes
/// does both steps inside one lock(_sync), so two guests submitting at the same
/// moment are handled one at a time and the second sees the first's booking.
/// The SQL version must keep this guarantee by doing the overlap check and the
/// INSERT/UPDATE in a single SERIALIZABLE transaction.
///
/// Every change is saved to disk first and only then applied in memory, so a
/// failed save never leaves a booking that exists on screen but not on disk.
/// </summary>
public class HotelStore
{
    public const int MaxNights = 30;

    private const string ConfirmationAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const string RoomTypesSection = "roomTypes";
    private const string RoomsSection = "rooms";
    private const string ReservationsSection = "reservations";

    /// <summary>
    /// Room types where guests pick a specific room (each themed room is a different
    /// experience). All other types are booked by type and assigned a room automatically.
    /// </summary>
    private static readonly HashSet<string> IndividuallyBookedTypes = new() { "themed" };

    private static readonly TimeZoneInfo HotelTimeZone = FindHotelTimeZone();

    private readonly object _sync = new();
    private readonly JsonDataFile _data;

    // Lists are never modified in place: changes build a new list, save it, then swap it in.
    private List<RoomType> _roomTypes;
    private List<Room> _rooms;
    private List<Reservation> _reservations;

    public HotelStore(JsonDataFile data, IConfiguration configuration)
    {
        _data = data;

        _roomTypes = data.Load<List<RoomType>>(RoomTypesSection) ?? DefaultRoomTypes();
        _rooms = data.Load<List<Room>>(RoomsSection) ?? DefaultRooms();

        var savedReservations = data.Load<List<Reservation>>(ReservationsSection);
        if (savedReservations is null)
        {
            // First run: start from the seed data and write it out.
            _reservations = new List<Reservation>();
            if (configuration.GetValue<bool>("Hotel:SeedSampleReservations"))
            {
                _reservations = SampleReservations();
            }
            data.Save(RoomTypesSection, _roomTypes);
            data.Save(RoomsSection, _rooms);
            data.Save(ReservationsSection, _reservations);
        }
        else
        {
            _reservations = savedReservations;
        }
    }

    /// <summary>Today's date in Memphis (Central time), regardless of server time zone.</summary>
    public static DateOnly Today() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, HotelTimeZone));

    public IReadOnlyList<RoomType> GetRoomTypes()
    {
        lock (_sync) return _roomTypes.ToList();
    }

    public IReadOnlyList<Room> GetRooms()
    {
        lock (_sync) return _rooms.ToList();
    }

    public IReadOnlyList<Reservation> GetReservations()
    {
        lock (_sync) return _reservations.ToList();
    }

    /// <summary>The options guests choose from, in display order (see BookableOption).</summary>
    public IReadOnlyList<BookableOption> GetBookableOptions()
    {
        lock (_sync) return BuildOptionsUnlocked();
    }

    /// <summary>For each option: how many of its rooms are free for the whole stay.</summary>
    public IReadOnlyList<(BookableOption Option, int AvailableRooms)> GetAvailability(DateOnly checkIn, DateOnly checkOut)
    {
        lock (_sync)
        {
            return BuildOptionsUnlocked()
                .Select(option => (option, option.Rooms.Count(room => IsFreeUnlocked(room, checkIn, checkOut))))
                .ToList();
        }
    }

    /// <summary>The name a guest sees for a reservation: the type ("Standard Room") or the theme ("The Elvis Room"), never the room number.</summary>
    public string GuestFacingName(int roomId)
    {
        lock (_sync)
        {
            return BuildOptionsUnlocked().First(o => o.Rooms.Any(r => r.Id == roomId)).Name;
        }
    }

    public StoreResult<Reservation> Book(string optionKey, string guestName, string guestEmail, string? guestPhone,
        int guests, DateOnly checkIn, DateOnly checkOut)
    {
        var datesError = ValidateDates(checkIn, checkOut);
        if (datesError is not null) return new(StoreStatus.Invalid, Message: datesError);

        lock (_sync)
        {
            var option = BuildOptionsUnlocked().FirstOrDefault(o => o.Key == optionKey);
            if (option is null) return new(StoreStatus.NotFound, Message: "That room option doesn't exist.");

            // Assign the first free room (lowest room number) for the whole stay.
            var room = option.Rooms.FirstOrDefault(r => IsFreeUnlocked(r, checkIn, checkOut));
            if (room is null)
            {
                return new(StoreStatus.Unavailable,
                    Message: $"Sorry, the {option.Name} was just booked for those dates. Please pick another option.");
            }

            var rate = option.PricePerNight;
            var nights = checkOut.DayNumber - checkIn.DayNumber;
            var reservation = new Reservation(
                NewConfirmationNumber(), room.Id, guestName.Trim(), guestEmail.Trim(),
                string.IsNullOrWhiteSpace(guestPhone) ? null : guestPhone.Trim(),
                guests, checkIn, checkOut, rate, rate * nights,
                ReservationStatus.Confirmed, DateTime.UtcNow);

            SaveReservations(new List<Reservation>(_reservations) { reservation });
            return new(StoreStatus.Ok, reservation);
        }
    }

    /// <summary>Guest lookup: requires both the confirmation number and the booking email.</summary>
    public Reservation? FindForGuest(string confirmationNumber, string email)
    {
        lock (_sync) return FindForGuestUnlocked(confirmationNumber, email);
    }

    public StoreResult<Reservation> ChangeDates(string confirmationNumber, string email, DateOnly checkIn, DateOnly checkOut)
    {
        var datesError = ValidateDates(checkIn, checkOut);
        if (datesError is not null) return new(StoreStatus.Invalid, Message: datesError);

        lock (_sync)
        {
            var existing = FindForGuestUnlocked(confirmationNumber, email);
            if (existing is null) return new(StoreStatus.NotFound, Message: "We couldn't find that reservation.");

            var lockedMessage = GuestCannotChangeReason(existing);
            if (lockedMessage is not null) return new(StoreStatus.Invalid, Message: lockedMessage);

            // Keep the guest's current room if it's free for the new dates; otherwise move
            // them to the first free room of the same option (same type or same theme).
            var option = BuildOptionsUnlocked().First(o => o.Rooms.Any(r => r.Id == existing.RoomId));
            var candidates = option.Rooms.OrderBy(r => r.Id == existing.RoomId ? 0 : 1);
            var room = candidates.FirstOrDefault(r => IsFreeUnlocked(r, checkIn, checkOut, ignore: existing));
            if (room is null)
            {
                return new(StoreStatus.Unavailable,
                    Message: $"The {option.Name} isn't available for those dates. Your original reservation is unchanged.");
            }

            // Keep the nightly rate the guest originally booked at.
            var updated = existing with
            {
                RoomId = room.Id,
                CheckIn = checkIn,
                CheckOut = checkOut,
                Total = existing.NightlyRate * (checkOut.DayNumber - checkIn.DayNumber),
            };
            SaveReservations(_reservations.Select(r => r == existing ? updated : r).ToList());
            return new(StoreStatus.Ok, updated);
        }
    }

    public StoreResult<Reservation> Cancel(string confirmationNumber, string email)
    {
        lock (_sync)
        {
            var existing = FindForGuestUnlocked(confirmationNumber, email);
            if (existing is null) return new(StoreStatus.NotFound, Message: "We couldn't find that reservation.");

            var lockedMessage = GuestCannotChangeReason(existing);
            if (lockedMessage is not null) return new(StoreStatus.Invalid, Message: lockedMessage);

            var updated = existing with { Status = ReservationStatus.Cancelled };
            SaveReservations(_reservations.Select(r => r == existing ? updated : r).ToList());
            return new(StoreStatus.Ok, updated);
        }
    }

    public StoreResult<Room> UpdateRoom(int roomId, string name, string description, bool outOfService)
    {
        lock (_sync)
        {
            var existing = _rooms.FirstOrDefault(r => r.Id == roomId);
            if (existing is null) return new(StoreStatus.NotFound, Message: "That room doesn't exist.");

            var updated = existing with { Name = name.Trim(), Description = description.Trim(), OutOfService = outOfService };
            var rooms = _rooms.Select(r => r == existing ? updated : r).ToList();
            _data.Save(RoomsSection, rooms);
            _rooms = rooms;
            return new(StoreStatus.Ok, updated);
        }
    }

    public StoreResult<RoomType> UpdateRoomType(string key, string description, decimal pricePerNight)
    {
        lock (_sync)
        {
            var existing = _roomTypes.FirstOrDefault(t => t.Key == key);
            if (existing is null) return new(StoreStatus.NotFound, Message: "That room type doesn't exist.");

            var updated = existing with { Description = description.Trim(), PricePerNight = pricePerNight };
            var roomTypes = _roomTypes.Select(t => t == existing ? updated : t).ToList();
            _data.Save(RoomTypesSection, roomTypes);
            _roomTypes = roomTypes;
            return new(StoreStatus.Ok, updated);
        }
    }

    private List<BookableOption> BuildOptionsUnlocked()
    {
        var options = new List<BookableOption>();
        foreach (var type in _roomTypes)
        {
            var rooms = _rooms.Where(r => r.TypeKey == type.Key).OrderBy(r => r.Number, StringComparer.Ordinal).ToList();
            if (IndividuallyBookedTypes.Contains(type.Key))
            {
                options.AddRange(rooms.Select(room => new BookableOption(
                    $"room-{room.Id}", room.Name, type.Key, room.Description, type.PricePerNight, true, new[] { room })));
            }
            else
            {
                options.Add(new BookableOption(type.Key, type.Name, type.Key, type.Description, type.PricePerNight, false, rooms));
            }
        }
        return options;
    }

    private bool IsFreeUnlocked(Room room, DateOnly checkIn, DateOnly checkOut, Reservation? ignore = null) =>
        !room.OutOfService &&
        !_reservations.Any(r => r != ignore && r.RoomId == room.Id && r.Overlaps(checkIn, checkOut));

    private void SaveReservations(List<Reservation> reservations)
    {
        _data.Save(ReservationsSection, reservations);
        _reservations = reservations;
    }

    private static string? ValidateDates(DateOnly checkIn, DateOnly checkOut)
    {
        if (checkIn < Today()) return "Check-in can't be in the past.";
        if (checkOut <= checkIn) return "Check-out must be after check-in.";
        if (checkOut.DayNumber - checkIn.DayNumber > MaxNights) return $"Online bookings are limited to {MaxNights} nights.";
        return null;
    }

    private static string? GuestCannotChangeReason(Reservation reservation)
    {
        if (reservation.Status == ReservationStatus.Cancelled) return "This reservation has already been cancelled.";
        if (reservation.CheckIn < Today()) return "This stay has already started. Please call the front desk to make changes.";
        return null;
    }

    private Reservation? FindForGuestUnlocked(string confirmationNumber, string email) =>
        _reservations.FirstOrDefault(r =>
            string.Equals(r.ConfirmationNumber, confirmationNumber.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.GuestEmail, email.Trim(), StringComparison.OrdinalIgnoreCase));

    private string NewConfirmationNumber(IEnumerable<Reservation>? existing = null)
    {
        var taken = (existing ?? _reservations).Select(r => r.ConfirmationNumber).ToHashSet();
        string number;
        do
        {
            number = "EH-" + RandomNumberGenerator.GetString(ConfirmationAlphabet, 8);
        } while (taken.Contains(number));
        return number;
    }

    private static List<RoomType> DefaultRoomTypes() => new()
    {
        new("standard", "Standard Room", "A comfortable room with decor that nods to Memphis soul and blues history.", 135m),
        new("suite", "Suite", "Extra room to spread out after a night on Beale Street.", 185m),
        new("themed", "Themed Room", "Three one-of-a-kind rooms dedicated to GloRilla, Elvis, and Justin Timberlake.", 220m),
    };

    private static List<Room> DefaultRooms()
    {
        var rooms = new List<Room>();
        for (var i = 1; i <= 8; i++)
        {
            rooms.Add(new Room(i, $"10{i}", $"Room 10{i}", "standard", "Queen bed, soul and blues decor.", false));
        }
        for (var i = 1; i <= 3; i++)
        {
            rooms.Add(new Room(8 + i, $"20{i}", $"Suite 20{i}", "suite", "King bed with a separate sitting area.", false));
        }
        rooms.Add(new Room(12, "301", "The GloRilla Room", "themed", "A bold tribute to Memphis's own GloRilla.", false));
        rooms.Add(new Room(13, "302", "The Elvis Room", "themed", "A nod to the King, with touches straight out of Graceland.", false));
        rooms.Add(new Room(14, "303", "The Justin Timberlake Room", "themed", "Celebrating Memphis-born Justin Timberlake.", false));
        return rooms;
    }

    /// <summary>Demo data (Development, first run only) so the calendar and status board aren't empty.</summary>
    private List<Reservation> SampleReservations()
    {
        var today = Today();
        var samples = new List<Reservation>();
        void Add(int roomId, string name, string email, int startOffset, int nights, ReservationStatus status = ReservationStatus.Confirmed)
        {
            var room = _rooms.First(r => r.Id == roomId);
            var rate = _roomTypes.First(t => t.Key == room.TypeKey).PricePerNight;
            samples.Add(new Reservation(NewConfirmationNumber(samples), roomId, name, email, "(901) 555-0100", 2,
                today.AddDays(startOffset), today.AddDays(startOffset + nights), rate, rate * nights, status,
                DateTime.UtcNow.AddDays(startOffset - 14)));
        }

        Add(1, "Ava Thompson", "ava.thompson@example.com", -12, 3);
        Add(9, "Marcus Reed", "marcus.reed@example.com", -6, 2);
        Add(2, "Jordan Ellis", "jordan.ellis@example.com", -1, 3);
        Add(13, "Priya Shah", "priya.shah@example.com", 0, 2);
        Add(10, "Leon Carter", "leon.carter@example.com", -2, 4);
        Add(4, "Grace Kim", "grace.kim@example.com", 2, 2);
        Add(12, "Dante Brooks", "dante.brooks@example.com", 3, 3);
        Add(5, "Hannah Lopez", "hannah.lopez@example.com", 5, 1, ReservationStatus.Cancelled);
        Add(14, "Sam Whitfield", "sam.whitfield@example.com", 9, 2);
        return samples;
    }

    private static TimeZoneInfo FindHotelTimeZone()
    {
        foreach (var id in new[] { "America/Chicago", "Central Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
        }
        return TimeZoneInfo.Local;
    }
}
