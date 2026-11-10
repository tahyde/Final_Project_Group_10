using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using MyApp.Data;
using static MyApp.Data.SqlDatabase;

namespace MyApp.Auth;

/// <summary>
/// Staff directory with hashed passwords, stored in the dbo.Staff table.
/// If the table is empty (first run), it is seeded from configuration
/// (Staff:SeedAccounts); after that the database wins, so username/password changes
/// made in the staff portal are kept. Only password hashes are stored, never plain
/// passwords. Usernames compare case-insensitively (the database's default collation).
/// </summary>
public class StaffStore
{
    public const string SecurityStampClaim = "security_stamp";

    private readonly SqlDatabase _db;
    private readonly PasswordHasher<StaffAccount> _hasher = new();

    public StaffStore(SqlDatabase db, IOptions<StaffSeedOptions> seedOptions)
    {
        _db = db;

        using var connection = db.Open();
        using var transaction = db.BeginLocked(connection, StaffLock);
        using (var count = Command(connection, transaction, "SELECT COUNT(*) FROM dbo.Staff;"))
        {
            if ((int)count.ExecuteScalar()! > 0) return;
        }

        foreach (var seed in seedOptions.Value.SeedAccounts)
        {
            var account = WithPassword(new StaffAccount
            {
                Username = seed.Username,
                DisplayName = seed.DisplayName,
                Role = seed.Role,
                PasswordHash = string.Empty,
                SecurityStamp = NewStamp(),
            }, seed.Password);

            using var insert = Command(connection, transaction,
                """
                INSERT INTO dbo.Staff (Username, PasswordHash, DisplayName, Role, SecurityStamp)
                VALUES (@username, @hash, @displayName, @role, @stamp);
                """,
                ("@username", account.Username), ("@hash", account.PasswordHash),
                ("@displayName", account.DisplayName), ("@role", account.Role), ("@stamp", account.SecurityStamp));
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public StaffAccount? ValidateCredentials(string username, string password)
    {
        using var connection = _db.Open();
        return Validate(connection, null, username, password);
    }

    public StaffAccount? FindByUsername(string username)
    {
        using var connection = _db.Open();
        return Find(connection, null, username);
    }

    /// <summary>True if the account still exists and its credentials haven't changed since the cookie was issued.</summary>
    public bool IsCurrent(string username, string? securityStamp)
    {
        var account = FindByUsername(username);
        return account is not null && account.SecurityStamp == securityStamp;
    }

    /// <summary>
    /// Changes a staff member's username and/or password after re-checking their current password.
    /// Returns the updated account, or an error message.
    /// </summary>
    public (StaffAccount? Account, string? Error) ChangeCredentials(
        string currentUsername, string currentPassword, string newUsername, string newPassword)
    {
        using var connection = _db.Open();
        using var transaction = _db.BeginLocked(connection, StaffLock);

        var account = Validate(connection, transaction, currentUsername, currentPassword);
        if (account is null)
        {
            return (null, "Current password is incorrect.");
        }

        var usernameChanged = !string.Equals(account.Username, newUsername, StringComparison.OrdinalIgnoreCase);
        if (usernameChanged && Find(connection, transaction, newUsername) is not null)
        {
            return (null, "That username is already taken.");
        }

        var updated = new StaffAccount
        {
            Username = newUsername,
            DisplayName = account.DisplayName,
            Role = account.Role,
            PasswordHash = account.PasswordHash,
            SecurityStamp = NewStamp(),
        };
        if (!string.IsNullOrEmpty(newPassword))
        {
            updated = WithPassword(updated, newPassword);
        }

        using (var command = Command(connection, transaction,
            """
            UPDATE dbo.Staff
            SET Username = @newUsername, PasswordHash = @hash, SecurityStamp = @stamp
            WHERE Username = @currentUsername;
            """,
            ("@newUsername", updated.Username), ("@hash", updated.PasswordHash),
            ("@stamp", updated.SecurityStamp), ("@currentUsername", account.Username)))
        {
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return (updated, null);
    }

    private StaffAccount? Validate(SqlConnection connection, SqlTransaction? transaction, string username, string password)
    {
        var account = Find(connection, transaction, username);
        if (account is null) return null;

        var result = _hasher.VerifyHashedPassword(account, account.PasswordHash, password);
        return result == PasswordVerificationResult.Success ? account : null;
    }

    private static StaffAccount? Find(SqlConnection connection, SqlTransaction? transaction, string username)
    {
        using var command = Command(connection, transaction,
            "SELECT Username, PasswordHash, DisplayName, Role, SecurityStamp FROM dbo.Staff WHERE Username = @username;",
            ("@username", username));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;

        return new StaffAccount
        {
            Username = reader.GetString(0),
            PasswordHash = reader.GetString(1),
            DisplayName = reader.GetString(2),
            Role = reader.GetString(3),
            SecurityStamp = reader.GetString(4),
        };
    }

    private StaffAccount WithPassword(StaffAccount account, string password) => new()
    {
        Username = account.Username,
        DisplayName = account.DisplayName,
        Role = account.Role,
        SecurityStamp = account.SecurityStamp,
        PasswordHash = _hasher.HashPassword(account, password),
    };

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
