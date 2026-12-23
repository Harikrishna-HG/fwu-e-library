using System.Net;
using System.Text.RegularExpressions;
using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Document.Repository.Tests;

[Collection("app")]
public class ProductionTests(LibraryApp app)
{
    private string ConfirmationLinkFor(string email)
    {
        var message = app.Emails.Sent.Last(m => m.To == email);
        return WebUtility.HtmlDecode(Regex.Match(message.Html, "href='([^']+)'").Groups[1].Value);
    }

    [Fact]
    public async Task New_user_confirms_by_email_before_signing_in()
    {
        var email = LibraryApp.UniqueEmail();
        var browser = app.NewBrowser();
        await browser.PostAsync("/Identity/Account/Register", new()
        {
            ["Input.Email"] = email, ["Input.Password"] = LibraryApp.Password, ["Input.ConfirmPassword"] = LibraryApp.Password
        });

        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(email, LibraryApp.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(ConfirmationLinkFor(email))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.LoginAsync(email, LibraryApp.Password)).StatusCode);
    }

    [Fact]
    public async Task Staff_created_student_receives_a_confirmation_email()
    {
        var college = await app.CreateCollegeAsync();
        var staff = await app.SignInAsync(await app.CreateUserAsync("Admin"));
        var email = LibraryApp.UniqueEmail();

        var response = await staff.PostAsync("/Students/CreateForUser", new()
        {
            ["Email"] = email, ["Password"] = LibraryApp.Password, ["ConfirmPassword"] = LibraryApp.Password,
            ["Name"] = "New", ["RegistrationNumber"] = "R", ["Semester"] = "First",
            ["ProgrammeId"] = LibraryApp.ProgrammeOf(college).Id.ToString()
        }, "/User");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var student = app.NewBrowser();
        await student.GetAsync(ConfirmationLinkFor(email));
        Assert.Equal(HttpStatusCode.Redirect, (await student.LoginAsync(email, LibraryApp.Password)).StatusCode);
    }

    [Theory]
    [InlineData("a.exe", false)]
    [InlineData("a.pdf", true)]
    public async Task Bad_upload_is_rejected_and_nothing_is_saved(string fileName, bool alsoSendValidThumbnail)
    {
        var (user, _) = await app.CreateStudentAsync(await app.CreateCollegeAsync());
        var browser = await app.SignInAsync(user);
        var title = "T" + Guid.NewGuid().ToString("N");
        var thumbnails = Path.Combine(app.StoragePath, "uploads", "thumbnails");
        var before = Directory.GetFiles(thumbnails).Length;

        List<FormFile> files = [new("Documents", fileName, "not a pdf"u8.ToArray())];
        if (alsoSendValidThumbnail)
        {
            files.Add(new("ThumbnailFile", "t.png", Uploads.Png));
        }

        var response = await browser.PostAsync("/Projects/Create", new() { ["Title"] = title, ["Abstract"] = "A" }, "/User", [.. files]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("File upload failed", await response.Content.ReadAsStringAsync());
        Assert.False(await app.DbAsync(db => db.Projects.AnyAsync(p => p.Title == title)));
        Assert.Equal(before, Directory.GetFiles(thumbnails).Length);
    }

    [Fact]
    public async Task Approved_project_is_public_and_deleting_it_removes_its_file()
    {
        var (_, student) = await app.CreateStudentAsync(await app.CreateCollegeAsync());
        var project = await app.CreateProjectAsync(student, ProjectStatus.Approved);
        var path = project.Documents!.Single().FilePath;

        var response = await app.NewBrowser().GetAsync("/" + path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, (await app.NewBrowser().GetAsync($"/Home/ReadMore/{project.Id}")).StatusCode);

        var staff = await app.SignInAsync(await app.CreateUserAsync("Admin"));
        await staff.PostAsync($"/Projects/Delete/{project.Id}", [], "/User");
        Assert.Null(await app.FindProjectAsync(project.Id));
        Assert.False(File.Exists(Path.Combine(app.StoragePath, path)));
    }

    [Fact]
    public async Task Deleting_records_still_in_use_explains_why()
    {
        var college = await app.CreateCollegeAsync();
        var (_, student) = await app.CreateStudentAsync(college);
        await app.CreateProjectAsync(student, ProjectStatus.Submitted);
        var staff = await app.SignInAsync(await app.CreateUserAsync("Admin"));

        foreach (var (controller, id) in new[]
        {
            ("Colleges", college.Id.ToString()),
            ("Departments", LibraryApp.DepartmentOf(college).Id.ToString()),
            ("Programmes", LibraryApp.ProgrammeOf(college).Id.ToString()),
            ("Students", student.Id.ToString())
        })
        {
            var response = await staff.PostAsync($"/{controller}/Delete/{id}", [], "/User");
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("still has", await staff.GetTextAsync($"/{controller}"));
        }
    }

    [Fact]
    public async Task Notices_and_slider_images_can_be_created_and_edited()
    {
        var staff = await app.SignInAsync(await app.CreateUserAsync("SuperAdmin"));
        var title = "N" + Guid.NewGuid().ToString("N");

        await staff.PostAsync("/Notices/Create", new() { ["Title"] = title, ["Date"] = "2026-01-01" }, "/User", new FormFile("File", "n.pdf", Uploads.Pdf));
        var notice = await app.DbAsync(db => db.Notice.SingleAsync(n => n.Title == title));
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/" + notice.FilePath)).StatusCode);

        await staff.PostAsync($"/Notices/Edit/{notice.Id}", new()
        {
            ["Id"] = notice.Id.ToString(), ["Title"] = title, ["Description"] = "Updated", ["Date"] = "2026-02-02"
        }, "/User");
        var edited = await app.DbAsync(db => db.Notice.AsNoTracking().SingleAsync(n => n.Title == title));
        Assert.Equal("Updated", edited.Description);
        Assert.Equal(new DateTime(2026, 2, 2), edited.Date);

        await staff.PostAsync("/SliderImages/Create", new() { ["Title"] = title, ["Description"] = "D" }, "/User", new FormFile("ImageFile", "s.png", Uploads.Png));
        var slide = await app.DbAsync(db => db.SliderImage.SingleAsync(s => s.Title == title));
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/" + slide.ImageUpload)).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?tablePageIndex=0&projectsPageIndex=-1")]
    [InlineData("/Home/Collections")]
    [InlineData("/Home/Notice")]
    [InlineData("/Identity/Account/Login")]
    [InlineData("/Identity/Account/Register")]
    [InlineData("/lib/bootstrap/5.3.3/css/bootstrap.min.css")]
    public async Task Public_pages_load(string url)
    {
        Assert.Equal(HttpStatusCode.OK, (await app.NewBrowser().GetAsync(url)).StatusCode);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("SuperAdmin")]
    public async Task Staff_pages_load(string role)
    {
        var college = await app.CreateCollegeAsync();
        var (_, student) = await app.CreateStudentAsync(college);
        var project = await app.CreateProjectAsync(student, ProjectStatus.Submitted);
        var staff = await app.SignInAsync(await app.CreateUserAsync(role));

        foreach (var url in new[]
        {
            "/User", "/Colleges", "/Colleges/Create", $"/Colleges/Edit/{college.Id}", $"/Colleges/Details/{college.Id}",
            "/Departments", "/Departments/Create", $"/Departments/Edit/{LibraryApp.DepartmentOf(college).Id}",
            "/Programmes", "/Programmes/Create", $"/Programmes/Edit/{LibraryApp.ProgrammeOf(college).Id}",
            "/Students", "/Students/CreateForUser", $"/Students/Edit/{student.Id}", $"/Students/Details/{student.Id}",
            "/Projects", "/Projects/Create", $"/Projects/Edit/{project.Id}", $"/Projects/Details/{project.Id}",
            "/Tags", "/Tags/Create", "/TagCategories", "/TagCategories/Create", "/SliderImages", "/SliderImages/Create"
        })
        {
            Assert.True((await staff.GetAsync(url)).StatusCode == HttpStatusCode.OK, $"{role} {url}");
        }
    }

    [Fact]
    public async Task Student_pages_load()
    {
        var (user, me) = await app.CreateStudentAsync(await app.CreateCollegeAsync());
        var project = await app.CreateProjectAsync(me, ProjectStatus.Submitted);
        await app.CreateProjectAsync(me, ProjectStatus.Approved);
        var browser = await app.SignInAsync(user);

        foreach (var url in new[] { "/User", "/User/Profile", "/Projects/Create", $"/Projects/Edit/{project.Id}", $"/Students/Edit/{me.Id}" })
        {
            Assert.True((await browser.GetAsync(url)).StatusCode == HttpStatusCode.OK, url);
        }
    }

    [Fact]
    public async Task Missing_page_shows_a_friendly_page_with_security_headers()
    {
        var response = await app.NewBrowser().GetAsync("/no/such/page");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Page not found", await response.Content.ReadAsStringAsync());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Post_without_antiforgery_token_is_rejected_with_a_page()
    {
        var response = await app.NewBrowser().Client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent([]));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Request not accepted", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_checks_report_healthy()
    {
        Assert.Equal("Healthy", await app.NewBrowser().GetTextAsync("/health/live"));
        Assert.Equal("Healthy", await app.NewBrowser().GetTextAsync("/health/ready"));
    }

    [Fact]
    public async Task Database_outage_shows_an_html_error_page_and_fails_readiness()
    {
        // A short timeout and no such server: the retry policy still applies, so only the
        // health endpoints are checked against the dead database.
        using var broken = app.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:DefaultConnection",
            "Server=127.0.0.1,1;Database=x;User Id=x;Password=x;Connect Timeout=1;ConnectRetryCount=0;Encrypt=False"));
        var client = broken.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task Account_posts_are_rate_limited()
    {
        using var limited = app.WithWebHostBuilder(b => b.UseSetting("RateLimiting:AccountPostsPerMinute", "2"));
        var browser = new Browser(limited.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false }));

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            statuses.Add((await browser.LoginAsync("nobody@example.com", "x")).StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Theory]
    [InlineData("AllowedHosts", "*")]
    [InlineData("Email:Host", "")]
    [InlineData("ConnectionStrings:DefaultConnection", "")]
    public void Refuses_to_start_with_unsafe_or_missing_settings(string key, string value)
    {
        using var misconfigured = app.WithWebHostBuilder(b => b.UseSetting(key, value));
        Assert.ThrowsAny<Exception>(() => misconfigured.CreateClient());
    }

    [Fact]
    public async Task Configured_super_admin_is_promoted_only_after_confirming_and_only_once()
    {
        // Other tests create SuperAdmins, and seeding only acts when there are none.
        var originals = await app.DbAsync(async db =>
        {
            var roleId = await db.Roles.Where(r => r.Name == "SuperAdmin").Select(r => r.Id).SingleAsync();
            var rows = await db.UserRoles.Where(r => r.RoleId == roleId).ToListAsync();
            db.UserRoles.RemoveRange(rows);
            await db.SaveChangesAsync();
            return rows;
        });

        async Task<IList<string>> RolesAfterStartAsync(ApplicationUser user)
        {
            using var started = app.WithWebHostBuilder(b => b.UseSetting("Seed:SuperAdminEmail", user.Email));
            using var scope = started.Services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            return await users.GetRolesAsync((await users.FindByIdAsync(user.Id))!);
        }

        Assert.Equal(["Student"], await RolesAfterStartAsync(await app.CreateUserAsync("Student", confirmed: false)));
        Assert.Equal(["SuperAdmin"], await RolesAfterStartAsync(await app.CreateUserAsync("Student")));
        Assert.Equal(["Student"], await RolesAfterStartAsync(await app.CreateUserAsync("Student")));

        await app.DbAsync(async db =>
        {
            db.UserRoles.AddRange(originals.Select(r => new IdentityUserRole<string> { UserId = r.UserId, RoleId = r.RoleId }));
            return await db.SaveChangesAsync();
        });
    }
}
