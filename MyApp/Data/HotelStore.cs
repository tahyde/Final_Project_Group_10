using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using MyApp.Models;
using static MyApp.Data.SqlDatabase;

namespace MyApp.Data;

/// <summary>
/// Rooms, prices, and reservations for all 14 rooms, stored in the SQL database
/// (see SqlDatabase). Controllers only talk to this class.
///
/// DOUBLE-BOOKING GUARD: every method that checks availability and then writes
/// runs inside one SERIALIZABLE transaction holding the database-wide booking lock
/// (SqlDatabase.BeginLocked). Two guests submitting at the same moment, even on
/// different servers, are handled one at a time, and the second sees the first's
/// booking. If anything fails before Commit(), nothing is saved.
/// </summary>
public class HotelStore
{
    public const int MaxNights = 30;

    private const string ConfirmationAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private const string ReservationColumns =
        "ConfirmationNumber, RoomId, GuestName, GuestEmail, GuestPhone, Guests, " +
        "CheckIn, CheckOut, NightlyRate, Total, Status, CreatedAtUtc";

    /// <summary>
    /// Room types where guests pick a specific room (each themed room is a different
    /// experience). All other types are booked by type and assigned a room automatically.
    /// </summary>
    private static readonly HashSet<string> IndividuallyBookedTypes = new() { "themed" };

    private static readonly TimeZoneInfo HotelTimeZone = FindHotelTimeZone();

    private readonly SqlDatabase _db;

    public HotelStore(SqlDatabase db, IConfiguration configuration)
    {
        _db = db;
        SeedIfEmpty(configuration.GetValue<bool>("Hotel:SeedSampleReservations"));
    }

    /// <summary>Today's date in Memphis (Central time), regardless of server time zone.</summary>
    public static DateOnly Today() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, HotelTimeZone));

    public IReadOnlyList<RoomType> GetRoomTypes()
    {
        using var connection = _db.Open();
        return LoadCatalog(connection, null).Types;
    }

    public IReadOnlyList<Room> GetRooms()
    {
        using var connection = _db.Open();
        return LoadCatalog(connection, null).Rooms;
    }

    public IReadOnlyList<Reservation> GetReservations()
    {
        using var connection = _db.Open();
        using var command = Command(connection, null, $"SELECT {ReservationColumns} FROM dbo.Reservations;");
        return ReadReservations(command);
    }

    /// <summary>The options guests choose from, in display order (see BookableOption).</summary>
    public IReadOnlyList<BookableOption> GetBookableOptions()
    {
        using var connection = _db.Open();
        return BuildOptions(LoadCatalog(connection, null));
    }

    /// <summary>For each option: how many of its rooms are free for the whole stay.</summary>
    public IReadOnlyList<(BookableOption Option, int AvailableRooms)> GetAvailability(DateOnly checkIn, DateOnly checkOut)
    {
        using var connection = _db.Open();
        var options = BuildOptions(LoadCatalog(connection, null));
        var taken = LoadOverlapping(connection, null, checkIn, checkOut);
        return options
            .Select(option => (option, option.Rooms.Count(room => IsFree(room, taken))))
            .ToList();
    }

    /// <summary>The name a guest sees for a reservation: the type ("Standard Room") or the theme ("The Elvis Room"), never the room number.</summary>
    public string GuestFacingName(int roomId) => GuestFacingNames()[roomId];

    /// <summary>GuestFacingName for every room at once (one database trip instead of one per reservation).</summary>
    public IReadOnlyDictionary<int, string> GuestFacingNames()
    {
        using var connection = _db.Open();
        return BuildOptions(LoadCatalog(connection, null))
            .SelectMany(option => option.Rooms.Select(room => (room.Id, option.Name)))
            .ToDictionary(pair => pair.Id, pair => pair.Name);
    }

    public StoreResult<Reservation> Book(string optionKey, string guestName, string guestEmail, string? guestPhone,
        int guests, DateOnly checkIn, DateOnly checkOut)
    {
        var datesError = ValidateDates(checkIn, checkOut);
        if (datesError is not null) return new(StoreStatus.Invalid, Message: datesError);

        using var connection = _db.Open();
        using var transaction = _db.BeginLocked(connection);

        var option = BuildOptions(LoadCatalog(connection, transaction)).FirstOrDefault(o => o.Key == optionKey);
        if (option is null) return new(StoreStatus.NotFound, Message: "That room option doesn't exist.");

        // Assign the first free room (lowest room number) for the whole stay.
        var taken = LoadOverlapping(connection, transaction, checkIn, checkOut);
        var room = option.Rooms.FirstOrDefault(r => IsFree(r, taken));
        if (room is null)
        {
            return new(StoreStatus.Unavailable,
                Message: $"Sorry, the {option.Name} was just booked for those dates. Please pick another option.");
        }

        var rate = option.PricePerNight;
        var nights = checkOut.DayNumber - checkIn.DayNumber;
        var reservation = new Reservation(
            NewConfirmationNumber(number => ConfirmationExists(connection, transaction, number)),
            room.Id, guestName.Trim(), guestEmail.Trim(),
            string.IsNullOrWhiteSpace(guestPhone) ? null : guestPhone.Trim(),
            guests, checkIn, checkOut, rate, rate * nights,
            ReservationStatus.Confirmed, DateTime.UtcNow);

        InsertReservation(connection, transaction, reservation);
        transaction.Commit();
        return new(StoreStatus.Ok, reservation);
    }

    /// <summary>Guest lookup: requires both the confirmation number and the booking email.</summary>
    public Reservation? FindForGuest(string confirmationNumber, string email)
    {
        using var connection = _db.Open();
        return FindForGuest(connection, null, confirmationNumber, email);
    }

    public StoreResult<Reservation> ChangeDates(string confirmationNumber, string email, DateOnly checkIn, DateOnly checkOut)
    {
        var datesError = ValidateDates(checkIn, checkOut);
        if (datesError is not null) return new(StoreStatus.Invalid, Message: datesError);

        using var connection = _db.Open();
        using var transaction = _db.BeginLocked(connection);

        var existing = FindForGuest(connection, transaction, confirmationNumber, email);
        if (existing is null) return new(StoreStatus.NotFound, Message: "We couldn't find that reservation.");

        var lockedMessage = GuestCannotChangeReason(existing);
        if (lockedMessage is not null) return new(StoreStatus.Invalid, Message: lockedMessage);

        // Keep the guest's current room if it's free for the new dates; otherwise move
        // them to the first free room of the same option (same type or same theme).
        var option = BuildOptions(LoadCatalog(connection, transaction)).First(o => o.Rooms.Any(r => r.Id == existing.RoomId));
        var taken = LoadOverlapping(connection, transaction, checkIn, checkOut)
            .Where(r => r.ConfirmationNumber != existing.ConfirmationNumber)
            .ToList();
        var room = option.Rooms
            .OrderBy(r => r.Id == existing.RoomId ? 0 : 1)
            .FirstOrDefault(r => IsFree(r, taken));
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
        using (var command = Command(connection, transaction,
            """
            UPDATE dbo.Reservations
            SET RoomId = @roomId, CheckIn = @checkIn, CheckOut = @checkOut, Total = @total
            WHERE ConfirmationNumber = @confirmation;
            """,
            ("@roomId", updated.RoomId), ("@checkIn", updated.CheckIn), ("@checkOut", updated.CheckOut),
            ("@total", updated.Total), ("@confirmation", updated.ConfirmationNumber)))
        {
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return new(StoreStatus.Ok, updated);
    }

    public StoreResult<Reservation> Cancel(string confirmationNumber, string email)
    {
        using var connection = _db.Open();
        using var transaction = _db.BeginLocked(connection);

        var existing = FindForGuest(connection, transaction, confirmationNumber, email);
        if (existing is null) return new(StoreStatus.NotFound, Message: "We couldn't find that reservation.");

        var lockedMessage = GuestCannotChangeReason(existing);
        if (lockedMessage is not null) return new(StoreStatus.Invalid, Message: lockedMessage);

        var updated = existing with { Status = ReservationStatus.Cancelled };
        using (var command = Command(connection, transaction,
            "UPDATE dbo.Reservations SET Status = @status WHERE ConfirmationNumber = @confirmation;",
            ("@status", updated.Status), ("@confirmation", updated.ConfirmationNumber)))
        {
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return new(StoreStatus.Ok, updated);
    }

    public StoreResult<Room> UpdateRoom(int roomId, string name, string description, bool outOfService)
    {
        using var connection = _db.Open();
        // Out-of-service changes availability, so wait for any booking in progress.
        using var transaction = _db.BeginLocked(connection);
        using var command = Command(connection, transaction,
            """
            UPDATE dbo.Rooms
            SET Name = @name, Description = @description, OutOfService = @outOfService
            OUTPUT inserted.RoomId, inserted.RoomNumber, inserted.Name, inserted.TypeKey,
                   inserted.Description, inserted.OutOfService
            WHERE RoomId = @roomId;
            """,
            ("@name", name.Trim()), ("@description", description.Trim()),
            ("@outOfService", outOfService), ("@roomId", roomId));

        Room? updated = null;
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read()) updated = ReadRoom(reader);
        }
        if (updated is null) return new(StoreStatus.NotFound, Message: "That room doesn't exist.");

        transaction.Commit();
        return new(StoreStatus.Ok, updated);
    }

    public StoreResult<RoomType> UpdateRoomType(string key, string description, decimal pricePerNight)
    {
        using var connection = _db.Open();
        using var transaction = _db.BeginLocked(connection);
        using var command = Command(connection, transaction,
            """
            UPDATE dbo.RoomTypes
            SET Description = @description, PricePerNight = @price
            OUTPUT inserted.TypeKey, inserted.Name, inserted.Description, inserted.PricePerNight
            WHERE TypeKey = @key;
            """,
            ("@description", description.Trim()), ("@price", pricePerNight), ("@key", key));

        RoomType? updated = null;
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read()) updated = ReadRoomType(reader);
        }
        if (updated is null) return new(StoreStatus.NotFound, Message: "That room type doesn't exist.");

        transaction.Commit();
        return new(StoreStatus.Ok, updated);
    }

    // ===== Reading from the database =====

    private static (List<RoomType> Types, List<Room> Rooms) LoadCatalog(SqlConnection connection, SqlTransaction? transaction)
    {
        using var command = Command(connection, transaction,
            """
            SELECT TypeKey, Name, Description, PricePerNight FROM dbo.RoomTypes ORDER BY SortOrder, TypeKey;
            SELECT RoomId, RoomNumber, Name, TypeKey, Description, OutOfService FROM dbo.Rooms ORDER BY RoomId;
            """);
        using var reader = command.ExecuteReader();

        var types = new List<RoomType>();
        while (reader.Read()) types.Add(ReadRoomType(reader));

        reader.NextResult();
        var rooms = new List<Room>();
        while (reader.Read()) rooms.Add(ReadRoom(reader));

        return (types, rooms);
    }

    /// <summary>Confirmed reservations that overlap [checkIn, checkOut).</summary>
    private static List<Reservation> LoadOverlapping(SqlConnection connection, SqlTransaction? transaction,
        DateOnly checkIn, DateOnly checkOut)
    {
        using var command = Command(connection, transaction,
            $"""
            SELECT {ReservationColumns} FROM dbo.Reservations
            WHERE Status = @confirmed AND CheckIn < @checkOut AND @checkIn < CheckOut;
            """,
            ("@confirmed", ReservationStatus.Confirmed), ("@checkIn", checkIn), ("@checkOut", checkOut));
        return ReadReservations(command);
    }

    private static Reservation? FindForGuest(SqlConnection connection, SqlTransaction? transaction,
        string confirmationNumber, string email)
    {
        // The database's default collation is case-insensitive, so "eh-abc" matches "EH-ABC".
        using var command = Command(connection, transaction,
            $"SELECT {ReservationColumns} FROM dbo.Reservations WHERE ConfirmationNumber = @confirmation AND GuestEmail = @email;",
            ("@confirmation", confirmationNumber.Trim()), ("@email", email.Trim()));
        return ReadReservations(command).FirstOrDefault();
    }

    private static bool ConfirmationExists(SqlConnection connection, SqlTransaction? transaction, string number)
    {
        using var command = Command(connection, transaction,
            "SELECT COUNT(*) FROM dbo.Reservations WHERE ConfirmationNumber = @confirmation;",
            ("@confirmation", number));
        return (int)command.ExecuteScalar()! > 0;
    }

    private static RoomType ReadRoomType(SqlDataReader reader) =>
        new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetDecimal(3));

    private static Room ReadRoom(SqlDataReader reader) =>
        new(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), reader.GetBoolean(5));

    private static List<Reservation> ReadReservations(SqlCommand command)
    {
        using var reader = command.ExecuteReader();
        var reservations = new List<Reservation>();
        while (reader.Read())
        {
            reservations.Add(new Reservation(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetInt32(5),
                DateOnly.FromDateTime(reader.GetDateTime(6)),
                DateOnly.FromDateTime(reader.GetDateTime(7)),
                reader.GetDecimal(8),
                reader.GetDecimal(9),
                Enum.Parse<ReservationStatus>(reader.GetString(10)),
                DateTime.SpecifyKind(reader.GetDateTime(11), DateTimeKind.Utc)));
        }
        return reservations;
    }

    // ===== Writing to the database =====

    private static void InsertReservation(SqlConnection connection, SqlTransaction transaction, Reservation r)
    {
        using var command = Command(connection, transaction,
            $"""
            INSERT INTO dbo.Reservations ({ReservationColumns})
            VALUES (@confirmation, @roomId, @name, @email, @phone, @guests,
                    @checkIn, @checkOut, @rate, @total, @status, @created);
            """,
            ("@confirmation", r.ConfirmationNumber), ("@roomId", r.RoomId), ("@name", r.GuestName),
            ("@email", r.GuestEmail), ("@phone", r.GuestPhone), ("@guests", r.Guests),
            ("@checkIn", r.CheckIn), ("@checkOut", r.CheckOut), ("@rate", r.NightlyRate),
            ("@total", r.Total), ("@status", r.Status), ("@created", r.CreatedAtUtc));
        command.ExecuteNonQuery();
    }

    /// <summary>First run against an empty database: add the 3 room types, 14 rooms, and (in Development) sample bookings.</summary>
    private void SeedIfEmpty(bool includeSampleReservations)
    {
        using var connection = _db.Open();
        using var transaction = _db.BeginLocked(connection);

        using (var count = Command(connection, transaction, "SELECT COUNT(*) FROM dbo.RoomTypes;"))
        {
            if ((int)count.ExecuteScalar()! > 0) return;
        }

        var types = DefaultRoomTypes();
        for (var i = 0; i < types.Count; i++)
        {
            using var command = Command(connection, transaction,
                "INSERT INTO dbo.RoomTypes (TypeKey, Name, Description, PricePerNight, SortOrder) VALUES (@key, @name, @description, @price, @sort);",
                ("@key", types[i].Key), ("@name", types[i].Name), ("@description", types[i].Description),
                ("@price", types[i].PricePerNight), ("@sort", i));
            command.ExecuteNonQuery();
        }

        var rooms = DefaultRooms();
        foreach (var room in rooms)
        {
            using var command = Command(connection, transaction,
                """
                INSERT INTO dbo.Rooms (RoomId, RoomNumber, Name, TypeKey, Description, OutOfService)
                VALUES (@id, @number, @name, @type, @description, @outOfService);
                """,
                ("@id", room.Id), ("@number", room.Number), ("@name", room.Name), ("@type", room.TypeKey),
                ("@description", room.Description), ("@outOfService", room.OutOfService));
            command.ExecuteNonQuery();
        }

        if (includeSampleReservations)
        {
            foreach (var reservation in SampleReservations(types, rooms))
            {
                InsertReservation(connection, transaction, reservation);
            }
        }

        transaction.Commit();
    }

    // ===== Rules (no database access) =====

    private static List<BookableOption> BuildOptions((List<RoomType> Types, List<Room> Rooms) catalog)
    {
        var options = new List<BookableOption>();
        foreach (var type in catalog.Types)
        {
            var rooms = catalog.Rooms.Where(r => r.TypeKey == type.Key).OrderBy(r => r.Number, StringComparer.Ordinal).ToList();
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

    /// <summary>Free = not out of service and none of the overlapping bookings are in this room.</summary>
    private static bool IsFree(Room room, IEnumerable<Reservation> overlapping) =>
        !room.OutOfService && !overlapping.Any(r => r.RoomId == room.Id);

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

    private static string NewConfirmationNumber(Func<string, bool> isTaken)
    {
        string number;
        do
        {
            number = "EH-" + RandomNumberGenerator.GetString(ConfirmationAlphabet, 8);
        } while (isTaken(number));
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

    /// <summary>Demo data (Development, empty database only) so the calendar and status board aren't empty.</summary>
    private static List<Reservation> SampleReservations(List<RoomType> types, List<Room> rooms)
    {
        var today = Today();
        var samples = new List<Reservation>();
        void Add(int roomId, string name, string email, int startOffset, int nights, ReservationStatus status = ReservationStatus.Confirmed)
        {
            var room = rooms.First(r => r.Id == roomId);
            var rate = types.First(t => t.Key == room.TypeKey).PricePerNight;
            var number = NewConfirmationNumber(n => samples.Any(s => s.ConfirmationNumber == n));
            samples.Add(new Reservation(number, roomId, name, email, "(901) 555-0100", 2,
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
