# FWU Central E-Library

A web library for academic projects at Far Western University. Students submit projects with an
abstract, thumbnail, tags and PDF documents; staff review them; approved projects can be searched,
read and downloaded by anyone.

## Roles

| Role | Can do |
|---|---|
| Visitor | Search, read and download approved projects; read notices |
| Student | Keep a profile; submit, edit and delete their own projects until they are approved |
| CollegeAdmin | Manage departments, programs, students and projects of **one** assigned college |
| Admin | Manage all colleges, plus tags and the homepage slider |
| SuperAdmin | Everything an Admin can, plus notices and role assignment |

New accounts are students. A SuperAdmin changes roles, and picks a CollegeAdmin's college, in
**Admin → Role Management**. A CollegeAdmin with no college assigned sees no data.

## Tech stack

ASP.NET Core MVC on .NET 10, with Razor Pages for account screens · Entity Framework Core 10 ·
SQL Server · ASP.NET Core Identity · Bootstrap 5, jQuery · MailKit for email · xUnit

## Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later and SQL Server
LocalDB (installed with Visual Studio) or another SQL Server.

```bash
cd Document.Repository
dotnet tool restore
dotnet ef database update
dotnet run
```

To use a different database, or to try real email:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<connection string>"
dotnet user-secrets set "Email:Host" "<smtp host>"
```

In Development, accounts work without confirming an email address, and emails are only logged unless
`Email:Host` is set.

### Create the first SuperAdmin

1. Register the account on the site.
2. Set `Seed:SuperAdminEmail` to its address:
   `dotnet user-secrets set "Seed:SuperAdminEmail" "you@example.com"`
3. Restart the app.

This only acts while no SuperAdmin exists.

## Tests

```bash
dotnet test
```

The tests run the real application against a temporary LocalDB database, which they create and delete.
Set `TEST_SQL_SERVER` to a connection string without a database name to use another server.

## Database changes

```bash
cd Document.Repository
dotnet ef migrations add <Name> -o Data/Migrations
dotnet ef database update
```

## Deploying

See [DEPLOYMENT-GUIDE.md](DEPLOYMENT-GUIDE.md).
