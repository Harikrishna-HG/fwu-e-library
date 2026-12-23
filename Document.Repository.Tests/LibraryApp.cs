using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Document.Repository.Tests;

[CollectionDefinition("app")]
public class AppCollection : ICollectionFixture<LibraryApp>;

public record SentEmail(string To, string Subject, string Html);

public class CapturingEmailSender : IEmailSender
{
    public List<SentEmail> Sent { get; } = [];

    public Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        lock (Sent) Sent.Add(new SentEmail(email, subject, htmlMessage));
        return Task.CompletedTask;
    }
}

/// <summary>
/// The real application in Production mode, on a throwaway SQL Server database built by the
/// real migrations. Set TEST_SQL_SERVER to use a server other than LocalDB.
/// </summary>
public class LibraryApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Passw0rd!x";

    private readonly string _database = "FwuLibraryTests_" + Guid.NewGuid().ToString("N");
    private readonly string _root = Directory.CreateTempSubdirectory("fwu-library-tests-").FullName;

    public CapturingEmailSender Emails { get; } = new();
    public string StoragePath => Path.Combine(_root, "storage");

    private string ConnectionString
    {
        get
        {
            var server = Environment.GetEnvironmentVariable("TEST_SQL_SERVER")
                ?? @"Server=(localdb)\mssqllocaldb;Trusted_Connection=True";
            return new SqlConnectionStringBuilder(server) { InitialCatalog = _database, MultipleActiveResultSets = true }.ConnectionString;
        }
    }

    public string BuildConnectionString() => ConnectionString;

    public static DbContextOptions<ApplicationDbContext> OptionsFor(string connectionString) =>
        new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionString).Options;

    public async Task InitializeAsync()
    {
        await using var context = new ApplicationDbContext(OptionsFor(ConnectionString));
        await context.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var context = new ApplicationDbContext(OptionsFor(ConnectionString));
        await context.Database.EnsureDeletedAsync();
        Directory.Delete(_root, recursive: true);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("AllowedHosts", "localhost");
        builder.UseSetting("Storage:RootPath", StoragePath);
        builder.UseSetting("DataProtection:KeysPath", Path.Combine(_root, "keys"));
        builder.UseSetting("Email:Host", "smtp.invalid");
        builder.UseSetting("Email:FromAddress", "library@example.com");
        builder.UseSetting("RateLimiting:RequestsPerMinute", "100000");
        builder.UseSetting("RateLimiting:AccountPostsPerMinute", "100000");
        builder.ConfigureTestServices(services => services.AddSingleton<IEmailSender>(Emails));
    }

    public Browser NewBrowser() => new(CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true
    }));

    public async Task<Browser> SignInAsync(ApplicationUser user)
    {
        var browser = NewBrowser();
        var response = await browser.LoginAsync(user.Email!, Password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return browser;
    }

    public async Task<T> DbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public static string UniqueEmail() => $"u{Guid.NewGuid():N}@example.com";

    public async Task<ApplicationUser> CreateUserAsync(string role, bool confirmed = true)
    {
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = UniqueEmail();
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = confirmed };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    public Task<College> CreateCollegeAsync() => DbAsync(async db =>
    {
        var college = new College
        {
            Id = Guid.NewGuid(), Name = "College " + Guid.NewGuid().ToString("N"),
            Contact = "1", CampusChief = "Chief", Address = "Address"
        };
        var department = new Department { Name = "Dept " + Guid.NewGuid().ToString("N"), Head = "Head", CollegeId = college.Id };
        department.Programmes = [new Programme { Name = "Prog " + Guid.NewGuid().ToString("N"), DepartmentId = 0 }];
        college.Departments = [department];
        db.Add(college);
        await db.SaveChangesAsync();
        return college;
    });

    public static Department DepartmentOf(College college) => college.Departments!.Single();
    public static Programme ProgrammeOf(College college) => DepartmentOf(college).Programmes!.Single();

    public async Task<(ApplicationUser User, Student Student)> CreateStudentAsync(College college)
    {
        var user = await CreateUserAsync("Student");
        var student = await DbAsync(async db =>
        {
            var entity = new Student
            {
                Name = "Student " + Guid.NewGuid().ToString("N"), RegistrationNumber = "R1",
                Semester = "First", ProgrammeId = ProgrammeOf(college).Id, UserId = user.Id
            };
            db.Add(entity);
            await db.SaveChangesAsync();
            return entity;
        });
        return (user, student);
    }

    /// <summary>Stores a project directly, with one PDF on disk.</summary>
    public async Task<Project> CreateProjectAsync(Student student, ProjectStatus status)
    {
        var path = $"uploads/{Guid.NewGuid()}.pdf";
        var fullPath = Path.Combine(StoragePath, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllBytesAsync(fullPath, Uploads.Pdf);

        return await DbAsync(async db =>
        {
            var project = new Project
            {
                Title = "Project " + Guid.NewGuid().ToString("N"), Abstract = "Abstract",
                CreatedDate = DateTime.Now, Status = status, StudentId = student.Id,
                Documents = [new Models.Entities.Document { FileName = "a.pdf", FileType = ".pdf", FilePath = path, ProjectId = 0 }]
            };
            db.Add(project);
            await db.SaveChangesAsync();
            return project;
        });
    }

    public Task<Project?> FindProjectAsync(int id) => DbAsync(db =>
        db.Projects.AsNoTracking().Include(p => p.Documents).FirstOrDefaultAsync(p => p.Id == id));
}

public static class Uploads
{
    public static readonly byte[] Pdf = "%PDF-1.4 test"u8.ToArray();
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
}

public record FormFile(string Field, string FileName, byte[] Content);

/// <summary>Submits forms the way a browser does: cookies plus the page's antiforgery token.</summary>
public partial class Browser(HttpClient client)
{
    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    public HttpClient Client => client;

    public Task<HttpResponseMessage> GetAsync(string url) => client.GetAsync(url);

    public async Task<string> GetTextAsync(string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    public Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        PostAsync("/Identity/Account/Login", new() { ["Input.Email"] = email, ["Input.Password"] = password });

    /// <param name="tokenPage">Any page with a form this user can open. Tokens are not tied to a page.</param>
    public async Task<HttpResponseMessage> PostAsync(
        string url, Dictionary<string, string> fields, string tokenPage = "/Identity/Account/Login", params FormFile[] files)
    {
        var page = await client.GetStringAsync(tokenPage);
        var token = TokenPattern().Match(page).Groups[1].Value;
        Assert.NotEmpty(token);

        var content = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" } };
        foreach (var (name, value) in fields)
        {
            content.Add(new StringContent(value), name);
        }
        foreach (var file in files)
        {
            var part = new ByteArrayContent(file.Content);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            content.Add(part, file.Field, file.FileName);
        }
        return await client.PostAsync(url, content);
    }
}
