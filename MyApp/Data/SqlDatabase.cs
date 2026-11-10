using System.Data;
using Microsoft.Data.SqlClient;

namespace MyApp.Data;

/// <summary>
/// The connection to the hotel's SQL Server database (currently MonsterASP.NET). Creates the four tables
/// (RoomTypes, Rooms, Reservations, Staff) on first start if they don't exist yet;
/// HotelStore and StaffStore then fill them with the seed data.
///
/// The connection string is never committed. Each machine sets it once with:
///   dotnet user-secrets set "ConnectionStrings:Hotel" 'Server=...;Database=...;User ID=...;Password=...;Encrypt=True;TrustServerCertificate=True;'
/// When deployed, set ConnectionStrings__Hotel in the host's settings instead.
/// </summary>
public class SqlDatabase
{
    public const string ConnectionStringName = "Hotel";

    /// <summary>Name of the database-wide lock every booking change holds (see BeginLocked).</summary>
    public const string BookingLock = "ernestine-bookings";
    public const string StaffLock = "ernestine-staff";

    private readonly string _connectionString;

    public SqlDatabase(IConfiguration configuration, ILogger<SqlDatabase> logger)
    {
        var configured = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                "No database connection string. From the MyApp folder, run:\n" +
                "  dotnet user-secrets set \"ConnectionStrings:Hotel\" '<connection string>'\n" +
                "Ask the teammate who owns the database for the string (see CLAUDE.md, \"Data is saved in...\").");
        }

        var builder = new SqlConnectionStringBuilder(configured);
        // Free/serverless SQL hosts can be slow to wake up after being idle, so allow up to a minute.
        if (builder.ConnectTimeout < 60) builder.ConnectTimeout = 60;
        _connectionString = builder.ConnectionString;

        logger.LogInformation("Hotel database: {Server} / {Database}", builder.DataSource, builder.InitialCatalog);
        CreateTablesIfMissing();
    }

    public SqlConnection Open()
    {
        var connection = new SqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// DOUBLE-BOOKING GUARD (SQL side): starts a SERIALIZABLE transaction and takes an
    /// exclusive database lock. Any other request that wants the same lock (from this
    /// server or any other copy of the app) waits until this transaction commits or
    /// rolls back, so "is the room free?" and "save the booking" happen as one step.
    /// </summary>
    public SqlTransaction BeginLocked(SqlConnection connection, string lockName = BookingLock)
    {
        var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        using var command = Command(connection, transaction,
            """
            DECLARE @result INT;
            EXEC @result = sp_getapplock @Resource = @name, @LockMode = 'Exclusive',
                                         @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 50001, 'The hotel is busy, please try again in a moment.', 1;
            """,
            ("@name", lockName));
        command.ExecuteNonQuery();
        return transaction;
    }

    /// <summary>Builds a parameterized command (never paste user input into SQL text).</summary>
    public static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = new SqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.Add(value switch
            {
                null => new SqlParameter(name, DBNull.Value),
                DateOnly date => new SqlParameter(name, SqlDbType.Date) { Value = date.ToDateTime(TimeOnly.MinValue) },
                DateTime time => new SqlParameter(name, SqlDbType.DateTime2) { Value = time },
                Enum e => new SqlParameter(name, SqlDbType.NVarChar, 20) { Value = e.ToString() },
                _ => new SqlParameter(name, value),
            });
        }
        return command;
    }

    private void CreateTablesIfMissing()
    {
        using var connection = Open();
        using var transaction = BeginLocked(connection, "ernestine-schema");
        using var command = Command(connection, transaction,
            """
            IF OBJECT_ID(N'dbo.RoomTypes', N'U') IS NULL
            CREATE TABLE dbo.RoomTypes (
                TypeKey       NVARCHAR(40)   NOT NULL PRIMARY KEY,
                Name          NVARCHAR(100)  NOT NULL,
                Description   NVARCHAR(300)  NOT NULL,
                PricePerNight DECIMAL(10, 2) NOT NULL,
                SortOrder     INT            NOT NULL
            );

            IF OBJECT_ID(N'dbo.Rooms', N'U') IS NULL
            CREATE TABLE dbo.Rooms (
                RoomId       INT           NOT NULL PRIMARY KEY,
                RoomNumber   NVARCHAR(10)  NOT NULL UNIQUE,
                Name         NVARCHAR(80)  NOT NULL,
                TypeKey      NVARCHAR(40)  NOT NULL REFERENCES dbo.RoomTypes (TypeKey),
                Description  NVARCHAR(300) NOT NULL,
                OutOfService BIT           NOT NULL DEFAULT 0
            );

            IF OBJECT_ID(N'dbo.Reservations', N'U') IS NULL
            CREATE TABLE dbo.Reservations (
                ConfirmationNumber NVARCHAR(20)   NOT NULL PRIMARY KEY,
                RoomId             INT            NOT NULL REFERENCES dbo.Rooms (RoomId),
                GuestName          NVARCHAR(100)  NOT NULL,
                GuestEmail         NVARCHAR(254)  NOT NULL,
                GuestPhone         NVARCHAR(30)   NULL,
                Guests             INT            NOT NULL,
                CheckIn            DATE           NOT NULL,
                CheckOut           DATE           NOT NULL,
                NightlyRate        DECIMAL(10, 2) NOT NULL,
                Total              DECIMAL(10, 2) NOT NULL,
                Status             NVARCHAR(20)   NOT NULL,
                CreatedAtUtc       DATETIME2      NOT NULL,
                CONSTRAINT CK_Reservations_Dates CHECK (CheckOut > CheckIn),
                INDEX IX_Reservations_Room_Dates (RoomId, CheckIn, CheckOut)
            );

            IF OBJECT_ID(N'dbo.Staff', N'U') IS NULL
            CREATE TABLE dbo.Staff (
                Username      NVARCHAR(50)  NOT NULL PRIMARY KEY,
                PasswordHash  NVARCHAR(500) NOT NULL,
                DisplayName   NVARCHAR(100) NOT NULL,
                Role          NVARCHAR(40)  NOT NULL,
                SecurityStamp NVARCHAR(64)  NOT NULL
            );
            """);
        command.ExecuteNonQuery();
        transaction.Commit();
    }
}
