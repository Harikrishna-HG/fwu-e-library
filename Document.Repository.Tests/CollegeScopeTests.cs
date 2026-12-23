using System.Net;
using Document.Repository.Data;
using Document.Repository.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Document.Repository.Tests;

[Collection("app")]
public class CollegeScopeTests(LibraryApp app)
{
    private async Task<Browser> SignInCollegeAdminAsync(College? college)
    {
        var admin = await app.CreateUserAsync("CollegeAdmin");
        await app.DbAsync(db => db.Users.Where(u => u.Id == admin.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.CollegeId, college == null ? null : college.Id)));
        return await app.SignInAsync(admin);
    }

    [Fact]
    public async Task College_admin_lists_only_their_college()
    {
        var mine = await app.CreateCollegeAsync();
        var theirs = await app.CreateCollegeAsync();
        var (_, myStudent) = await app.CreateStudentAsync(mine);
        var (_, theirStudent) = await app.CreateStudentAsync(theirs);
        var myProject = await app.CreateProjectAsync(myStudent, ProjectStatus.Submitted);
        var theirProject = await app.CreateProjectAsync(theirStudent, ProjectStatus.Submitted);
        var browser = await SignInCollegeAdminAsync(mine);

        async Task Check(string url, string visible, string hidden)
        {
            var text = await browser.GetTextAsync(url);
            Assert.Contains(visible, text);
            Assert.DoesNotContain(hidden, text);
        }

        await Check("/Colleges", mine.Name, theirs.Name);
        await Check("/Departments", LibraryApp.DepartmentOf(mine).Name, LibraryApp.DepartmentOf(theirs).Name);
        await Check("/Departments/Create", mine.Name, theirs.Name);
        await Check("/Programmes", LibraryApp.ProgrammeOf(mine).Name, LibraryApp.ProgrammeOf(theirs).Name);
        await Check("/Programmes/Create", mine.Name, theirs.Name);
        await Check("/Students", myStudent.Name, theirStudent.Name);
        await Check("/Students/CreateForUser", mine.Name, theirs.Name);
        await Check("/Projects", myProject.Title, theirProject.Title);
        await Check("/Projects/Create", myStudent.Name, theirStudent.Name);
    }

    [Fact]
    public async Task College_admin_cannot_reach_another_colleges_records()
    {
        var mine = await app.CreateCollegeAsync();
        var theirs = await app.CreateCollegeAsync();
        var (_, student) = await app.CreateStudentAsync(theirs);
        var project = await app.CreateProjectAsync(student, ProjectStatus.Submitted);
        var department = LibraryApp.DepartmentOf(theirs).Id;
        var programme = LibraryApp.ProgrammeOf(theirs).Id;
        var browser = await SignInCollegeAdminAsync(mine);

        string[] records = [$"Colleges|{theirs.Id}", $"Departments|{department}", $"Programmes|{programme}", $"Students|{student.Id}", $"Projects|{project.Id}"];
        foreach (var record in records)
        {
            var (controller, id) = (record.Split('|')[0], record.Split('|')[1]);
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/{controller}/Details/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/{controller}/Edit/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await browser.PostAsync($"/{controller}/Edit/{id}", new() { ["Id"] = id }, "/User")).StatusCode);
            if (controller != "Colleges")
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync($"/{controller}/Delete/{id}", [], "/User")).StatusCode);
            }
        }

        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync("/Projects/ChangeStatus",
            new() { ["id"] = project.Id.ToString(), ["status"] = "Approved" }, "/User")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/" + project.Documents!.Single().FilePath)).StatusCode);
        Assert.Equal(ProjectStatus.Submitted, (await app.FindProjectAsync(project.Id))!.Status);
    }

    [Fact]
    public async Task College_admin_cannot_move_records_into_another_college()
    {
        var mine = await app.CreateCollegeAsync();
        var theirs = await app.CreateCollegeAsync();
        var department = LibraryApp.DepartmentOf(mine);
        var browser = await SignInCollegeAdminAsync(mine);

        await browser.PostAsync($"/Departments/Edit/{department.Id}", new()
        {
            ["Id"] = department.Id.ToString(), ["Name"] = "X", ["Head"] = "H", ["CollegeId"] = theirs.Id.ToString()
        }, "/User");
        await browser.PostAsync("/Programmes/Create", new()
        {
            ["Name"] = "Intruder", ["DepartmentId"] = LibraryApp.DepartmentOf(theirs).Id.ToString()
        }, "/User");

        Assert.Equal(mine.Id, await app.DbAsync(db => db.Departments.Where(d => d.Id == department.Id).Select(d => d.CollegeId).SingleAsync()));
        Assert.False(await app.DbAsync(db => db.Programmes.AnyAsync(p => p.Name == "Intruder")));
    }

    [Fact]
    public async Task College_admin_manages_their_own_college()
    {
        var mine = await app.CreateCollegeAsync();
        var (_, student) = await app.CreateStudentAsync(mine);
        var project = await app.CreateProjectAsync(student, ProjectStatus.Submitted);
        var browser = await SignInCollegeAdminAsync(mine);

        await browser.PostAsync("/Projects/ChangeStatus", new() { ["id"] = project.Id.ToString(), ["status"] = "Approved" }, "/User");
        Assert.Equal(ProjectStatus.Approved, (await app.FindProjectAsync(project.Id))!.Status);

        // A staff correction must not take an approved project offline.
        await browser.PostAsync($"/Projects/Edit/{project.Id}", new()
        {
            ["Id"] = project.Id.ToString(), ["Title"] = "Corrected", ["Abstract"] = "A", ["StudentId"] = student.Id.ToString()
        }, "/User");
        var saved = await app.FindProjectAsync(project.Id);
        Assert.Equal("Corrected", saved!.Title);
        Assert.Equal(ProjectStatus.Approved, saved.Status);
        Assert.Single(saved.Documents!);

        await browser.PostAsync($"/Colleges/Edit/{mine.Id}", new()
        {
            ["Id"] = mine.Id.ToString(), ["Name"] = mine.Name, ["Contact"] = "999", ["CampusChief"] = "C", ["Address"] = "A"
        }, "/User");
        Assert.Equal("999", await app.DbAsync(db => db.Colleges.Where(c => c.Id == mine.Id).Select(c => c.Contact).SingleAsync()));
    }

    [Theory]
    [InlineData("/Colleges/Create")]
    [InlineData("/Tags/Create")]
    [InlineData("/TagCategories/Create")]
    [InlineData("/Roles")]
    public async Task College_admin_cannot_change_shared_data(string url)
    {
        var browser = await SignInCollegeAdminAsync(await app.CreateCollegeAsync());
        Assert.Contains("AccessDenied", (await browser.GetAsync(url)).Headers.Location?.ToString());
    }

    [Fact]
    public async Task Unassigned_college_admin_sees_nothing_and_is_told_why()
    {
        var college = await app.CreateCollegeAsync();
        var browser = await SignInCollegeAdminAsync(null);

        Assert.DoesNotContain(college.Name, await browser.GetTextAsync("/Colleges"));
        Assert.Contains("No college is assigned", await browser.GetTextAsync("/User"));
    }

    [Fact]
    public async Task Super_admin_must_choose_a_college_for_a_college_admin()
    {
        var college = await app.CreateCollegeAsync();
        var target = await app.CreateUserAsync("Student");
        var browser = await app.SignInAsync(await app.CreateUserAsync("SuperAdmin"));

        Task<Guid?> CollegeOf() => app.DbAsync(db => db.Users.Where(u => u.Id == target.Id).Select(u => u.CollegeId).SingleAsync());
        var fields = new Dictionary<string, string> { ["UserId"] = target.Id, ["SelectedRoles"] = "CollegeAdmin" };

        var rejected = await browser.PostAsync("/Roles/AssignRole", fields, "/User");
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        Assert.Contains("Select the college", await rejected.Content.ReadAsStringAsync());

        fields["CollegeId"] = college.Id.ToString();
        Assert.Equal(HttpStatusCode.Redirect, (await browser.PostAsync("/Roles/AssignRole", fields, "/User")).StatusCode);
        Assert.Equal(college.Id, await CollegeOf());

        fields["SelectedRoles"] = "Student";
        await browser.PostAsync("/Roles/AssignRole", fields, "/User");
        Assert.Null(await CollegeOf());
    }

    [Fact]
    public async Task Migration_assigns_existing_college_admins_who_created_exactly_one_college()
    {
        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(app.BuildConnectionString())
        {
            InitialCatalog = "FwuLibraryTests_" + Guid.NewGuid().ToString("N")
        }.ConnectionString;
        await using var db = new ApplicationDbContext(LibraryApp.OptionsFor(connectionString));

        try
        {
            await db.GetService<IMigrator>().MigrateAsync("AddIndexesAndRestrictDeleteBehaviors");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO AspNetRoles (Id, Name) VALUES ('r1', 'CollegeAdmin');
                INSERT INTO AspNetUsers (Id, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES ('one', 1, 0, 0, 1, 0), ('two', 1, 0, 0, 1, 0), ('student', 1, 0, 0, 1, 0);
                INSERT INTO AspNetUserRoles (UserId, RoleId) VALUES ('one', 'r1'), ('two', 'r1');
                INSERT INTO Colleges (Id, Name, Contact, CampusChief, Address, CreatedByUserId) VALUES
                    ('11111111-1111-1111-1111-111111111111', 'A', '1', 'c', 'a', 'one'),
                    ('22222222-2222-2222-2222-222222222222', 'B', '1', 'c', 'a', 'two'),
                    ('33333333-3333-3333-3333-333333333333', 'C', '1', 'c', 'a', 'two'),
                    ('44444444-4444-4444-4444-444444444444', 'D', '1', 'c', 'a', 'student');
                """);

            // The generated script, as used for deployments, because it batches statements
            // differently from MigrateAsync. Run twice: it must be safe to repeat.
            var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            var batches = System.Text.RegularExpressions.Regex.Split(script, @"^GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
            await db.Database.OpenConnectionAsync(); // Transactions in the script span batches
            foreach (var batch in batches.Concat(batches).Where(b => !string.IsNullOrWhiteSpace(b)))
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.CommandText = batch;
                await command.ExecuteNonQueryAsync();
            }

            var assigned = await db.Users.ToDictionaryAsync(u => u.Id, u => u.CollegeId);
            Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), assigned["one"]);
            Assert.Null(assigned["two"]);
            Assert.Null(assigned["student"]);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
