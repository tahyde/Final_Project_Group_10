namespace MyApp.Auth;

public class StaffAccount
{
    public required string Username { get; init; }
    public required string PasswordHash { get; init; }
    public required string DisplayName { get; init; }
    public required string Role { get; init; }

    /// <summary>
    /// Changes whenever the username or password changes. It is stored in the login
    /// cookie, so cookies issued before a credential change stop working.
    /// </summary>
    public required string SecurityStamp { get; init; }
}
