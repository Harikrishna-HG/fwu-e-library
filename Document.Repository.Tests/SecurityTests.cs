using System.Net;
using System.Text.RegularExpressions;
using Document.Repository.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace Document.Repository.Tests;

[Collection("app")]
public class SecurityTests(LibraryApp app)
{
    private static bool IsDenied(HttpResponseMessage response) =>
        response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden
        || response.Headers.Location?.ToString().Contains("AccessDenied") == true;

    [Fact]
    public async Task Search_results_escape_every_value()
    {
        var page = await (await app.NewBrowser().GetAsync("/Home/Collections")).Content.ReadAsStringAsync();
        Assert.Contains("searchResults.innerHTML", page);
        Assert.DoesNotMatch(new Regex(@"\$\{project\.\w+(\}| \|\||\.length > )"), page);
    }

    [Fact]
    public async Task Registration_page_never_reveals_the_confirmation_link()
    {
        var user = await app.CreateUserAsync("Student", confirmed: false);
        var known = await app.NewBrowser().GetTextAsync($"/Identity/Account/RegisterConfirmation?email={user.Email}");
        Assert.DoesNotContain("ConfirmEmail?", known);

        var unknown = await app.NewBrowser().GetAsync("/Identity/Account/RegisterConfirmation?email=nobody@example.com");
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
    }

    [Fact]
    public async Task Repeated_wrong_passwords_lock_the_account()
    {
        var user = await app.CreateUserAsync("Student");
        var browser = app.NewBrowser();
        for (var i = 0; i < 5; i++)
        {
            await browser.LoginAsync(user.Email!, "Wrong-Passw0rd!");
        }

        var response = await browser.LoginAsync(user.Email!, LibraryApp.Password);
        Assert.Contains("Lockout", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Student_cannot_submit_as_someone_else()
    {
        var college = await app.CreateCollegeAsync();
        var (user, me) = await app.CreateStudentAsync(college);
        var (_, other) = await app.CreateStudentAsync(college);
        var title = "T" + Guid.NewGuid().ToString("N");

        var browser = await app.SignInAsync(user);
        await browser.PostAsync("/Projects/Create",
            new() { ["Title"] = title, ["Abstract"] = "A", ["StudentId"] = other.Id.ToString() }, "/User",
            new FormFile("Documents", "a.pdf", Uploads.Pdf));

        var saved = await app.DbAsync(db => db.Projects.SingleAsync(p => p.Title == title));
        Assert.Equal(me.Id, saved.StudentId);
    }

    [Fact]
    public async Task Student_cannot_reassign_a_project()
    {
        var college = await app.CreateCollegeAsync();
        var (user, me) = await app.CreateStudentAsync(college);
        var (_, other) = await app.CreateStudentAsync(college);
        var project = await app.CreateProjectAsync(me, ProjectStatus.Submitted);

        var browser = await app.SignInAsync(user);
        await browser.PostAsync($"/Projects/Edit/{project.Id}", new()
        {
            ["Id"] = project.Id.ToString(), ["Title"] = "New", ["Abstract"] = "A", ["StudentId"] = other.Id.ToString()
        }, "/User");

        var saved = await app.FindProjectAsync(project.Id);
        Assert.Equal("New", saved!.Title);
        Assert.Equal(me.Id, saved.StudentId);
    }

    [Fact]
    public async Task Student_cannot_open_or_change_other_students_records()
    {
        var college = await app.CreateCollegeAsync();
        var (user, _) = await app.CreateStudentAsync(college);
        var (_, other) = await app.CreateStudentAsync(college);
        var project = await app.CreateProjectAsync(other, ProjectStatus.Submitted);

        var browser = await app.SignInAsync(user);
        Assert.True(IsDenied(await browser.GetAsync($"/Projects/Edit/{project.Id}")), "project edit page");
        Assert.True(IsDenied(await browser.GetAsync($"/Students/Edit/{other.Id}")), "student edit page");
        Assert.True(IsDenied(await browser.PostAsync($"/Projects/Delete/{project.Id}", [], "/User")), "project delete");
        Assert.NotNull(await app.FindProjectAsync(project.Id));
    }

    [Theory]
    [InlineData(ProjectStatus.Approved)]
    [InlineData(ProjectStatus.Published)]
    public async Task Student_cannot_change_an_approved_project(ProjectStatus status)
    {
        var (user, me) = await app.CreateStudentAsync(await app.CreateCollegeAsync());
        var project = await app.CreateProjectAsync(me, status);

        var browser = await app.SignInAsync(user);
        await browser.PostAsync($"/Projects/Edit/{project.Id}", new()
        {
            ["Id"] = project.Id.ToString(), ["Title"] = "Changed", ["Abstract"] = "A", ["StudentId"] = me.Id.ToString()
        }, "/User");
        await browser.PostAsync($"/Projects/Delete/{project.Id}", [], "/User");

        var saved = await app.FindProjectAsync(project.Id);
        Assert.Equal(project.Title, saved!.Title);
        Assert.Equal(status, saved.Status);
    }

    [Fact]
    public async Task Student_edit_of_a_rejected_project_returns_it_for_review()
    {
        var (user, me) = await app.CreateStudentAsync(await app.CreateCollegeAsync());
        var project = await app.CreateProjectAsync(me, ProjectStatus.Rejected);

        var browser = await app.SignInAsync(user);
        await browser.PostAsync($"/Projects/Edit/{project.Id}", new()
        {
            ["Id"] = project.Id.ToString(), ["Title"] = "Fixed", ["Abstract"] = "A", ["StudentId"] = me.Id.ToString()
        }, "/User");

        var saved = await app.FindProjectAsync(project.Id);
        Assert.Equal("Fixed", saved!.Title);
        Assert.Equal(ProjectStatus.Submitted, saved.Status);
    }

    [Fact]
    public async Task Pdf_of_an_unapproved_project_is_private()
    {
        var college = await app.CreateCollegeAsync();
        var (owner, me) = await app.CreateStudentAsync(college);
        var (stranger, _) = await app.CreateStudentAsync(college);

        // Uploaded through the site so the file is wherever the application puts it.
        var title = "T" + Guid.NewGuid().ToString("N");
        var browser = await app.SignInAsync(owner);
        await browser.PostAsync("/Projects/Create",
            new() { ["Title"] = title, ["Abstract"] = "A", ["StudentId"] = me.Id.ToString() }, "/User",
            new FormFile("Documents", "a.pdf", Uploads.Pdf));
        var project = await app.DbAsync(db => db.Projects.Include(p => p.Documents).SingleAsync(p => p.Title == title));
        var url = "/" + project.Documents!.Single().FilePath;

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.NewBrowser().GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await app.SignInAsync(stranger)).GetAsync(url)).StatusCode);
    }
}
