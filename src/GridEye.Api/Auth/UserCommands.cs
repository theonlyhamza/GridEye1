namespace GridEye.Api.Auth;

/// <summary>Account administration from the server's command line. There is no self-registration.</summary>
public static class UserCommands
{
    private static readonly string[] Names = ["create-user", "import-users", "reset-password", "disable-user", "enable-user"];

    public static bool IsCommand(string[] args) => args.Length > 0 && Names.Contains(args[0]);

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        using var scope = services.CreateScope();
        var accounts = scope.ServiceProvider.GetRequiredService<StaffAccounts>();

        switch (args)
        {
            case ["create-user", var user, var fullName]:
                return await CreateAsync(accounts, user, fullName);

            case ["import-users", var file]:
                // CSV from the university: username,full name (a header row is optional).
                var failures = 0;
                foreach (var line in await File.ReadAllLinesAsync(file))
                {
                    var parts = line.Split(',', 2, StringSplitOptions.TrimEntries);
                    if (line.Trim().Length == 0 || parts[0].Equals("username", StringComparison.OrdinalIgnoreCase)) continue;
                    if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0)
                    {
                        Console.WriteLine($"Skipped invalid line: {line}");
                        failures++;
                        continue;
                    }
                    failures += await CreateAsync(accounts, parts[0], parts[1].Trim('"'));
                }
                return failures == 0 ? 0 : 1;

            case ["reset-password", var user]:
                var password = await accounts.ResetPasswordAsync(user);
                Console.WriteLine(password is null ? $"No such user: {user}" : $"{user}  temporary password: {password}");
                return password is null ? 1 : 0;

            case ["disable-user" or "enable-user", var user]:
                var found = await accounts.SetActiveAsync(user, args[0] == "enable-user");
                Console.WriteLine(found ? $"{user}: {args[0]} done." : $"No such user: {user}");
                return found ? 0 : 1;

            default:
                Console.WriteLine("Usage: create-user <username> \"<full name>\" | import-users <file.csv> | " +
                                  "reset-password <username> | disable-user <username> | enable-user <username>");
                return 1;
        }
    }

    private static async Task<int> CreateAsync(StaffAccounts accounts, string user, string fullName)
    {
        var password = await accounts.CreateAsync(user, fullName);
        Console.WriteLine(password is null ? $"Already exists: {user}" : $"{user}  temporary password: {password}");
        return password is null ? 1 : 0;
    }
}
