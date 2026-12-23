# Deployment guide

These steps apply to any host that can run .NET 10: IIS, Azure App Service, or a Linux server.

## What you need

- A domain name with an HTTPS certificate. Sign-in does not work over plain HTTP.
- A SQL Server database.
- An SMTP account. New users cannot sign in until they confirm by email.
- Two folders **outside** the application folder that the app can write to: one for uploads and one
  for keys.

## 1. Get the build

Every successful CI run has an artifact named `fwu-e-library` containing:

- `app/`: the published application
- `migrate.sql`: a script that brings any earlier database up to date, and is safe to run again

To build it yourself:

```bash
dotnet publish Document.Repository -c Release -o publish/app
cd Document.Repository && dotnet tool restore
dotnet ef migrations script --idempotent -o ../publish/migrate.sql
```

## 2. Settings

Supply these as environment variables. Never commit them.

| Variable | Required | Purpose |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | | `Production`, which is also the default |
| `ConnectionStrings__DefaultConnection` | Yes | SQL Server connection string |
| `AllowedHosts` | Yes | The site's host names, separated by `;`. `*` is refused, because emailed links are built from the host name |
| `Email__Host` | Yes | SMTP server |
| `Email__FromAddress` | Yes | Sender address |
| `Email__Port` | | Default `587` |
| `Email__UserName`, `Email__Password` | | SMTP sign-in |
| `Email__Security` | | `StartTls` (default), `SslOnConnect` for port 465, or `None` for a trusted local relay |
| `Email__FromName` | | Default `FWU Central E-Library` |
| `Storage__RootPath` | Strongly advised | Folder for uploads. The default is `wwwroot`, which a redeploy may replace |
| `DataProtection__KeysPath` | Strongly advised | Folder for sign-in keys. If keys are lost, everyone is signed out and emailed links stop working. Keep it private |
| `ReverseProxy__KnownProxies__0` | If proxied from another machine | IP address of the proxy |
| `ReverseProxy__KnownNetworks__0` | If proxied from another machine | Proxy network, such as `10.0.0.0/8` |
| `Seed__SuperAdminEmail` | First deploy | See step 5 |
| `RateLimiting__RequestsPerMinute` | | Page requests per IP address, default `300` |
| `RateLimiting__AccountPostsPerMinute` | | Sign-in and registration attempts per IP address, default `30` |

The app stops at startup with an explanation if a required setting is missing.

**Campus networks:** if many people share one public IP address, they share its rate limits. Raise
both limits if users report "Too many requests".

**Behind a proxy:** a proxy on the same machine is trusted automatically. For any other, set the
proxy variables. Otherwise the app cannot see that requests used HTTPS, which causes redirect loops,
and every visitor counts as one IP address. On Azure App Service, set
`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` instead.

## 3. Database

Back up the database, then run `migrate.sql` against it before starting the new version:

```bash
sqlcmd -S <server> -d <database> -I -b -i migrate.sql
```

`-I` is needed for the script's filtered indexes, and `-b` stops at the first error.

**Upgrading from a version without `CollegeId`:** each CollegeAdmin is now limited to one college. The
script assigns those who created exactly one college. Everyone else sees no data until a SuperAdmin
assigns their college in Role Management.

## 4. Start the app

- **IIS:** install the .NET 10 Hosting Bundle and point a site at `app/`. The application pool identity
  needs write access to the uploads and keys folders.
- **Linux:** run `dotnet Document.Repository.dll` as a service behind a proxy such as nginx. Set
  nginx's `client_max_body_size` to `100m` so it accepts the same upload size as the app.
- **Azure App Service:** deploy `app/`. Put uploads and keys under `/home/data`
  (`D:\home\data` on Windows), which survives redeploys.

**Existing uploads:** when you first set `Storage__RootPath`, copy the `uploads`, `notice`,
`SliderImages` and `images/user` folders from the old `wwwroot` into it.

The app keeps uploads on local disk, so run one instance, or give all instances the same shared
folders.

## 5. Create the first SuperAdmin

1. Register on the site and confirm the email.
2. Set `Seed__SuperAdminEmail` to that address and restart.

This only acts while no SuperAdmin exists.

## 6. Check it works

- `/health/live` returns `Healthy` when the process is running.
- `/health/ready` returns `Healthy` when the database is reachable as well. Use this for monitoring.
  Probes must send a host name listed in `AllowedHosts`.
- Register a test account and confirm that the email arrives.
- Submit a project with a PDF, approve it, and open it while signed out.

## Backups

Back up these three together, daily:

1. The database
2. The uploads folder
3. The keys folder

Practise a restore before going live.

## Rolling back

Keep the previous `app/` folder. If a release fails, put it back and restart. Restore the database
backup only if the older version cannot run on the new schema. The `CollegeId` change only adds a
column, so the previous version still runs, but without the one-college limit.
