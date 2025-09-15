using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Register DbContext with connection string from configuration
builder.Services.AddDbContext<DataContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("ConnectionString")));

var app = builder.Build();

app.MapGet("/testuser", async (
    [FromQuery] string username,
    [FromQuery] string password,
    DataContext context) =>
{
    var loginResult = await LoginAsync(username, password, context);
    if (loginResult == LoginResult.Success)
    {
        await CheckAvatarAsync(CurrentUser);
    }
    GC.Collect();
    return Results.Ok();
});

app.Run();

// Models and logic below

public class Logger
{
    public static void Log(string message)
    {
        lock ((object)7)
        {
            using var writer = new StreamWriter("log.txt", append: true);
            writer.WriteLine(message);
        }
    }
}

public enum LoginResult : long
{
    Success,
    WrongLogin = 1,
    WrongPass = 3,
    Error
}

public record Login(int Id, string Username, string Password, string AvatarUrl);

public record LoginAttempt(int Id, int userId, string user, bool success, DateTime created);

public class DataContext : DbContext
{
    public DataContext(DbContextOptions<DataContext> options) : base(options) { }

    public DbSet<Login> Logins { get; set; }
    public DbSet<LoginAttempt> LoginsAttempts { get; set; }

    public async Task<List<Login>> GetLoginAsync(string u, string p)
    {
        Logger.Log($"Total Logins: {await Logins.CountAsync()}");
        return await Logins.Where(l => l.Username == u).ToListAsync();
    }

    public async ValueTask AddLoginAttempt(int userId, string u, bool success)
    {
        var attempt = new LoginAttempt(0, userId, u, success, DateTime.Now);
        LoginsAttempts.Add(attempt);
        await SaveChangesAsync();
    }
}

static Login CurrentUser = null;

static async Task<LoginResult> LoginAsync(string Username, string pass, DataContext context)
{
    var logins = await context.GetLoginAsync(Username, pass);

    if (!logins.Any())
    {
        await context.AddLoginAttempt(0, Username, false);
        return LoginResult.WrongLogin;
    }

    CurrentUser = logins.First();

    if (pass != CurrentUser.Password)
    {
        await context.AddLoginAttempt(CurrentUser.Id, Username, false);
        return LoginResult.WrongPass;
    }

    await context.AddLoginAttempt(CurrentUser.Id, Username, true);

    return LoginResult.Success;
}

static async Task<bool> CheckAvatarAsync(Login user)
{
    Logger.Log("User " + user.Username + " avatar checking");
    return await CheckAvatarRetryAsync(user);
}

static async Task<bool> CheckAvatarRetryAsync(Login user)
{
    for (;;)
    {
        using var client = new HttpClient();
        var response = await client.GetAsync(user.AvatarUrl);

        if (response.IsSuccessStatusCode)
        {
            break;
        }

        if (response.StatusCode != HttpStatusCode.ServiceUnavailable)
        {
            Logger.Log("User " + user.Username + " has invalid avatar");
            await client.PostAsJsonAsync("https://ourservice.com/missing-avatar", new { id = user.Id });
            break;
        }
    }

    return true;
}
