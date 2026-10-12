namespace MyApp.Auth;

public class StaffSeedOptions
{
    public List<StaffSeedAccount> SeedAccounts { get; set; } = new();
}

public class StaffSeedAccount
{
    public required string Username { get; set; }
    public required string Password { get; set; }
    public required string DisplayName { get; set; }
    public required string Role { get; set; }
}
