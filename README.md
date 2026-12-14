# Victor Fitness Management System (VFMS)

[![Contributors][contributors-badge]][contributors-url]
[![Forks][forks-badge]][forks-url]
[![Stars][stars-badge]][stars-url]
[![Issues][issues-badge]][issues-url]

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="src/VFMS.Client/wwwroot/brand/logo-remove.png">
    <img src="src/VFMS.Client/wwwroot/brand/logo-dark.png" alt="Victor Fitness logo" width="160">
  </picture>
</p>
<h3 align="center">Victor Fitness</h3>
<p align="center">
  A role-based platform for gym memberships, training schedules and front-desk operations, built with Blazor WebAssembly and ASP.NET Core.
</p>
<p align="center">
  <a href="#screenshots"><strong>View Feature Screenshots</strong></a> &middot;
  <a href="#documentation">Explore the Docs</a> &middot;
  <a href="https://github.com/viehai/SEP490_G144_VFMS/issues">Report Bug</a> &middot;
  <a href="https://github.com/viehai/SEP490_G144_VFMS/issues/new">Request Feature</a>
</p>

<details>
<summary>Table of Contents</summary>

1. [About The Project](#about-the-project)
2. [Feature screenshots](#screenshots)
3. [Key Features](#key-features)
4. [User Roles](#user-roles)
5. [Built With](#built-with)
6. [Architecture and Project Structure](#architecture-and-project-structure)
7. [Getting Started](#getting-started)
8. [Testing](#testing)
9. [Documentation](#documentation)
10. [Known Limitations](#known-limitations)
11. [Contributors](#contributors)

</details>

## About The Project

VFMS connects the gym floor to the front desk. A customer can choose a package online, pay by bank transfer or at the counter, and use the resulting membership to check in. Trainers and Yoga instructors manage their sessions in the same system that receptionists use for arrivals, locker keys and payments. Managers and administrators have separate views of gym operations and account activity.

## Screenshots

[Membership catalog](#membership-catalog) · [Yoga timetable](#yoga-timetable) · [Front-desk lockers](#front-desk-lockers) · [Personal workout plan](#personal-workout-plan)

### Membership catalog

Customers compare prices, package duration and freeze allowances before adding a plan to their cart. The catalog below uses sample prices.

![One-, three- and six-month gym packages with prices, freeze terms and cart buttons](docs/assets/readme/membership-catalog.png)

### Yoga timetable

Visitors can filter the weekly schedule by instructor or difficulty. Each class shows its studio, time and remaining places.

![Weekly Yoga timetable with Hatha, Vinyasa and restorative classes and the places available in each](docs/assets/readme/yoga-timetable.png)

### Front-desk lockers

Receptionists can see which lockers are available for rental. In this example, locker A04 is under maintenance. The desk records a safety check before returning it to service.

![Front-desk locker grid with A04 selected for maintenance, the safety check and key deposit](docs/assets/readme/locker-desk.png)

### Personal workout plan

Members use their fitness survey to generate a plan and mark exercises complete. This example uses the built-in full-body template and shows one of thirteen exercises completed.

![Fitness survey beside a weekly plan with Treadmill Walk marked complete and the remaining exercises for day one](docs/assets/readme/workout-plan.png)

[Administrator dashboard](docs/assets/readme/dashboard.png) · [Public home page](docs/assets/readme/home.png) · [Sign-in screen](docs/assets/readme/sign-in.png)

## Key Features

- **Memberships and payments** — Buy or renew a package, apply a voucher, download an invoice and request a freeze. Receptionists can confirm cash payments, and a SePay webhook reconciles qualifying VietQR transfers.
- **Personal training** — Managers review trainer applications and set up PT packages. Trainers publish availability, and customers can choose a trainer and schedule one-to-one sessions.
- **Yoga** — Manage studios and class schedules, book a place or join a waitlist. Instructors can mark an assigned session’s attendance from the roster or scan a member’s QR code.
- **Lockers** — Rent or renew a locker, track key handover at the desk and settle the deposit when the key is returned.
- **Check-in and access** — Staff can check people in and out at the desk or use the camera kiosk. Members can present a QR code or enroll a face profile with consent. The browser extracts a descriptor and the API stores the encrypted template.
- **Workout planning** — A fitness survey guides plan generation. Members can track exercise completion and change exercises. The service can use Gemini or build a plan from a seeded template when generation is unavailable.
- **Gym operations and commerce** — Members report faulty equipment, staff submit purchase proposals and managers review repairs. The system also handles supplement pickup or delivery orders and competition registrations.
- **Administration and communication** — Role-specific dashboards, business reports and audit logs support oversight. Staff and customers can exchange consultation messages, while announcements and notification inboxes keep users informed.

## User Roles

| Access | Typical actions |
| --- | --- |
| Guest (anonymous visitor) | Browse the package catalog, trainers, Yoga timetable and public announcements. |
| Customer | Buy packages, view transactions, order supplements and start a consultation. |
| Member | Renew or freeze an eligible membership, book Yoga classes and use check-in credentials. |
| PT (personal trainer) | Maintain a trainer profile, set weekly availability and manage one-to-one sessions. |
| YogaInstructor | Propose classes, view assigned sessions and record attendance. |
| Staff | Create walk-in accounts, confirm cash payments, handle check-ins and hand over locker keys. |
| Manager | Set package and locker policies, review freeze and procurement requests, and monitor gym activity. |
| Admin | Manage internal accounts and roles, lock or unlock accounts, and review audit logs and reports. |

`YogaInstructor` is an authenticated role assigned during trainer onboarding and checked by the Yoga endpoints. Booking and access also depend on the member’s package and its validity.

## Built With

![.NET 8](https://img.shields.io/badge/.NET_8-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![Blazor WebAssembly](https://img.shields.io/badge/Blazor-512BD4?style=for-the-badge&logo=blazor&logoColor=white)
![C#](https://img.shields.io/badge/C%23-1A7F26?style=for-the-badge)
![ASP.NET Core](https://img.shields.io/badge/ASP.NET_Core-512BD4?style=for-the-badge)
![SQL Server](https://img.shields.io/badge/SQL_Server-CC2927?style=for-the-badge)
![Entity Framework Core](https://img.shields.io/badge/Entity_Framework_Core-512BD4?style=for-the-badge)<br>
![Tailwind CSS](https://img.shields.io/badge/Tailwind_CSS-087E99?style=for-the-badge&logo=tailwindcss&logoColor=white)
![SignalR](https://img.shields.io/badge/SignalR-512BD4?style=for-the-badge)
![xUnit](https://img.shields.io/badge/xUnit-333333?style=for-the-badge)
![SePay](https://img.shields.io/badge/SePay-1769AA?style=for-the-badge)

### AI & Computer Vision

![FaceNet embedding storage](https://img.shields.io/badge/FaceNet-1768BB?style=for-the-badge)
![Gemini AI](https://img.shields.io/badge/Gemini_AI-2869D9?style=for-the-badge&logo=googlegemini&logoColor=white)

Gemini generates workout plans. The browser extracts face descriptors with face-api.js, and the API stores them encrypted in `FaceNetEmbedding`.

### Technology Versions

| Layer | Technology |
| --- | --- |
| Browser | Blazor WebAssembly 8.0.10, Razor components and Tailwind CSS 3.4.17 |
| API | ASP.NET Core Web API on .NET 8, Swagger UI via Swashbuckle 6.9.0 |
| Persistence | SQL Server with Entity Framework Core 8.0.10 and versioned migrations |
| Authentication | JWT bearer 8.0.10, refresh tokens and BCrypt.Net-Next 4.0.3 |
| Realtime updates | ASP.NET Core SignalR and the .NET SignalR client 8.0.10 |
| Validation and mapping | FluentValidation 11.10.0 and Mapster 7.4.0 |
| Tests | xUnit 2.5.3, ASP.NET Core TestHost 8.0.10 and EF Core SQL Server 8.0.10 |

<p align="right"><a href="#victor-fitness-management-system-vfms">Back to top</a></p>

## Architecture and Project Structure

The browser and API run as separate processes and share request and response types through `VFMS.Contracts`.

```mermaid
flowchart LR
    client["Blazor client"] -->|HTTPS / JSON| api["ASP.NET Core API"]
    api -->|EF Core| db[("SQL Server")]
    api -.->|SignalR updates| client
```

During checkout, an API controller passes the order to the membership purchase service. The service checks the buyer and package, then saves the order through a repository. Subscribed views listen on `/hubs/realtime` and fetch fresh data when it changes.

| Project path | Responsibility |
| --- | --- |
| [src/VFMS.Client](src/VFMS.Client/) | Public site, member self-service, staff workspaces and HTTP clients. |
| [src/VFMS.API](src/VFMS.API/) | Controllers, authentication, dependency injection and the SignalR hub. |
| [src/VFMS.Contracts](src/VFMS.Contracts/) | Shared requests, responses and input validators. |
| [src/VFMS.Application](src/VFMS.Application/) | Use cases, business rules and interfaces for persistence and external services. |
| [src/VFMS.Domain](src/VFMS.Domain/) | Entities, domain enums and exceptions. |
| [src/VFMS.Infrastructure](src/VFMS.Infrastructure/) | EF Core context, repositories, migrations, payment and email adapters, and background workers. |
| [tests](tests/) | Unit, client and integration test projects. |

## Getting Started

Install Git, a .NET SDK that can build `net8.0`, the .NET 8 and ASP.NET Core 8 runtimes, and a local SQL Server instance. The example below uses SQL Server Express LocalDB on Windows. The commands target individual project files so they also work with SDKs that predate the [`.slnx` solution format](SEP490_G144_VFMS.slnx).

### Clone and restore

```sh
git clone https://github.com/viehai/SEP490_G144_VFMS.git
cd SEP490_G144_VFMS
dotnet restore src/VFMS.API/VFMS.API.csproj
dotnet restore src/VFMS.Client/VFMS.Client.csproj
dotnet dev-certs https --trust
```

### Configure the local database and API

From the repository root, run this PowerShell example. It selects a database reserved for local development and generates a JWT signing key. For another SQL Server installation, replace `$localDb` with the connection string for your own development database. The SQL login needs permission to apply migrations and, for a new database, to create it.

```powershell
$apiProject = 'src/VFMS.API/VFMS.API.csproj'
$localDb = 'Server=(localdb)\MSSQLLocalDB;Database=VFMS_LocalDev;Integrated Security=True;TrustServerCertificate=True'
$keyBytes = [byte[]]::new(32)
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($keyBytes)
$rng.Dispose()
$signingKey = [Convert]::ToBase64String($keyBytes)

dotnet user-secrets set 'ConnectionStrings:DefaultConnection' $localDb --project $apiProject
dotnet user-secrets set 'JwtSettings:Secret' $signingKey --project $apiProject
dotnet user-secrets set 'JwtSettings:Issuer' 'vfms-local-api' --project $apiProject
dotnet user-secrets set 'JwtSettings:Audience' 'vfms-local-client' --project $apiProject
dotnet user-secrets set 'Cors:AllowedOrigins:0' 'https://localhost:7246' --project $apiProject
```

The API already has a `UserSecretsId`. On startup it calls `Database.MigrateAsync()` and seeds the gym, roles, an administrator account and workout data. Check the destination database before starting the API.

### Start the API and client

In the first terminal, start the API and wait for Swagger to respond. The HTTPS launch profile enables Development mode. [Local Swagger UI](https://localhost:7148/swagger)

```sh
dotnet run --project src/VFMS.API/VFMS.API.csproj --launch-profile https
```

In a second terminal at the repository root, start the client. Open the home page to browse as a guest, or register a customer account. [Local VFMS](https://localhost:7246/)

```sh
dotnet run --project src/VFMS.Client/VFMS.Client.csproj --launch-profile https
```

If you change ports, set the client’s `ApiBaseUrl` to the API address (default `https://localhost:7148/`) and the API’s `Cors:AllowedOrigins` array to the exact client origin (default `https://localhost:7246`). The browser reads the URL from the [client development settings](src/VFMS.Client/wwwroot/appsettings.Development.json).

The client serves a compiled Tailwind stylesheet. Node.js is only needed when regenerating that file after a styling change. The command is in the [frontend guidelines](VFMS_FRONTEND_GUIDELINES.md).

### Optional external services

Set these values on the **API** when exercising the corresponding feature. Use API user secrets or environment variables. In environment variable names, replace each `:` with `__`.

| Feature | Configuration |
| --- | --- |
| Gemini workout plans | Set `Gemini:ApiKey` for model access. `Gemini:Model`, `Gemini:FallbackModel` and `Gemini:TimeoutSeconds` control model selection and timeout. Seeded plans provide a local fallback. |
| VietQR and SePay | Configure `BankId`, `AccountNumber` and `AccountName` under `MembershipPayments`. Set `MembershipPayments:WebhookSecret` for signed callbacks or `MembershipPayments:ApiKey` for API-key mode. SePay must be able to reach `POST /api/v1/commerce/payment/webhook/sepay` to confirm a transfer. |
| Email and account setup | Configure `Smtp:Host`, `Smtp:Port`, `Smtp:Security`, `Smtp:FromEmail` and, for an authenticated relay, `Smtp:Username` and `Smtp:Password`. Point `PasswordReset:ResetUrl` and `CustomerPasswordSetup:SetupUrl` to the client’s `/auth/reset-password` and `/auth/setup-password` pages. |

## Testing

Run any suite from the repository root.

```sh
dotnet test tests/VFMS.UnitTests/VFMS.UnitTests.csproj
dotnet test tests/VFMS.ClientTests/VFMS.ClientTests.csproj
dotnet test tests/VFMS.IntegrationTests/VFMS.IntegrationTests.csproj
```

- **Unit tests** exercise service rules such as freeze eligibility, vouchers and scheduling.
- **Client tests** cover role navigation, API calls and page state, including checkout and notifications.
- **Integration tests** exercise endpoints with ASP.NET Core TestHost. All relational tests use the SQL Server provider with disposable databases. The test login needs permission to create and drop databases on a dedicated test instance. Application connection strings are never used.

On Windows the default test instance is SQL Server Express LocalDB (`(localdb)\MSSQLLocalDB`). To run against SQL Server Developer on localhost, use the following PowerShell commands. On other platforms set the same environment variable using your test instance credentials.

```powershell
$env:VFMS_TEST_SQLSERVER_CONNECTION = 'Server=localhost;Integrated Security=True;TrustServerCertificate=True'
dotnet test tests/VFMS.IntegrationTests/VFMS.IntegrationTests.csproj --logger 'trx;LogFileName=integration-sqlserver.trx' --results-directory TestResults
```

`VFMS_TEST_SQLSERVER_CONNECTION` takes precedence over the legacy `VFMS_TEST_SQL` variable for every fixture. An unavailable instance fails the database tests. The [SQL Server fixture](tests/VFMS.IntegrationTests/SqlServerTestDatabase.cs) migrates a unique database per test class and clears application rows between cases. Concurrent requests open separate connections to the same seeded database. Migration and upgrade tests use their own disposable databases.

## Documentation

| Start here | What you’ll find |
| --- | --- |
| [Development guidelines](VFMS_DEVELOPMENT_GUIDELINES.md) | Project conventions, architecture and domain terminology. |
| [Frontend guidelines](VFMS_FRONTEND_GUIDELINES.md) | Razor organization, design tokens and the Tailwind build command. |
| [Backend guidelines](VFMS_BACKEND_GUIDELINES.md) | Business rules for membership, training and gym operations. |
| [Password recovery API](VFMS_PASSWORD_RECOVERY_API.md) | Reset endpoints, token lifecycle and SMTP configuration. |
| [Membership payment sequence](docs/diagrams/membership-package-payment-sequence.md) | The calls from package selection through VietQR checkout and SePay settlement. |
| [Entity relationship diagram](VFMS%20Erd.drawio.svg) | Relationships among the gym’s core records. |

## Known Limitations

- The public facility map uses a fixed set of zones and equipment. For current gym attendance, staff use the active check-in list.
- Camera-based face enrollment needs browser camera permission and access to the external face-model files.

## Contributors

The project’s [GitHub contributors graph][contributors-url] lists the people who contributed to VFMS.

[contributors-badge]: https://img.shields.io/github/contributors/viehai/SEP490_G144_VFMS?style=for-the-badge
[contributors-url]: https://github.com/viehai/SEP490_G144_VFMS/graphs/contributors
[forks-badge]: https://img.shields.io/github/forks/viehai/SEP490_G144_VFMS?style=for-the-badge
[forks-url]: https://github.com/viehai/SEP490_G144_VFMS/forks
[stars-badge]: https://img.shields.io/github/stars/viehai/SEP490_G144_VFMS?style=for-the-badge
[stars-url]: https://github.com/viehai/SEP490_G144_VFMS/stargazers
[issues-badge]: https://img.shields.io/github/issues/viehai/SEP490_G144_VFMS?style=for-the-badge
[issues-url]: https://github.com/viehai/SEP490_G144_VFMS/issues
