using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using MyApp.Data;

namespace MyApp.Auth;

/// <summary>
/// Staff directory with hashed passwords, saved in the JSON data file (see JsonDataFile).
/// On first run (no "staff" section in the file yet) it is seeded from configuration
/// (Staff:SeedAccounts); after that the file wins, so username/password changes made
/// in the staff portal survive restarts. Only password hashes are stored, never
/// plain passwords.
/// TEMPORARY: replace with a SQL staff table later (see CLAUDE.md "Planned architecture");
/// the PasswordHasher usage below can stay the same.
/// </summary>
public class StaffStore
{
    public const string SecurityStampClaim = "security_stamp";

    private const string StaffSection = "staff";

    private readonly object _sync = new();
    private readonly JsonDataFile _data;
    private readonly PasswordHasher<StaffAccount> _hasher = new();

    // Never modified in place: changes build a new dictionary, save it, then swap it in.
    private Dictionary<string, StaffAccount> _accountsByUsername;

    public StaffStore(JsonDataFile data, IOptions<StaffSeedOptions> seedOptions)
    {
        _data = data;

        var saved = data.Load<List<StaffAccount>>(StaffSection);
        if (saved is not null)
        {
            _accountsByUsername = ToDictionary(saved);
            return;
        }

        var seeded = seedOptions.Value.SeedAccounts.Select(seed => WithPassword(new StaffAccount
        {
            Username = seed.Username,
            DisplayName = seed.DisplayName,
            Role = seed.Role,
            PasswordHash = string.Empty,
            SecurityStamp = NewStamp(),
        }, seed.Password)).ToList();

        data.Save(StaffSection, seeded);
        _accountsByUsername = ToDictionary(seeded);
    }

    public StaffAccount? ValidateCredentials(string username, string password)
    {
        lock (_sync)
        {
            if (!_accountsByUsername.TryGetValue(username, out var account))
            {
                return null;
            }

            var result = _hasher.VerifyHashedPassword(account, account.PasswordHash, password);
            return result == PasswordVerificationResult.Success ? account : null;
        }
    }

    public StaffAccount? FindByUsername(string username)
    {
        lock (_sync)
        {
            return _accountsByUsername.TryGetValue(username, out var account) ? account : null;
        }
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
        lock (_sync)
        {
            var account = ValidateCredentials(currentUsername, currentPassword);
            if (account is null)
            {
                return (null, "Current password is incorrect.");
            }

            var usernameChanged = !string.Equals(currentUsername, newUsername, StringComparison.OrdinalIgnoreCase);
            if (usernameChanged && _accountsByUsername.ContainsKey(newUsername))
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

            var accounts = _accountsByUsername.Values
                .Where(a => !string.Equals(a.Username, currentUsername, StringComparison.OrdinalIgnoreCase))
                .Append(updated)
                .ToList();
            _data.Save(StaffSection, accounts);
            _accountsByUsername = ToDictionary(accounts);
            return (updated, null);
        }
    }

    private StaffAccount WithPassword(StaffAccount account, string password) => new()
    {
        Username = account.Username,
        DisplayName = account.DisplayName,
        Role = account.Role,
        SecurityStamp = account.SecurityStamp,
        PasswordHash = _hasher.HashPassword(account, password),
    };

    private static Dictionary<string, StaffAccount> ToDictionary(IEnumerable<StaffAccount> accounts) =>
        accounts.ToDictionary(a => a.Username, StringComparer.OrdinalIgnoreCase);

    private static string NewStamp() => Guid.NewGuid().ToString("N");
}
