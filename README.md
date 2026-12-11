# BloodLink

BloodLink coordinates urgent blood requests between requesters, donors, and authorized hospital staff. The Android client talks to a self-hosted ASP.NET Core API. SQL Server stores workflow state and the notification inbox. SignalR delivers foreground updates, and the API can ask Gemini to select from bounded guidance or triage codes. The stack runs without Firebase services or the Google Maps SDK.

## Features by role

| Role | What the user can do |
| --- | --- |
| Donor | Create and maintain a donor profile, set availability and alert preferences, and choose whether to share a location for matching. Review invitations, accept or decline a pledge, open hospital directions during an active accepted pledge, and see confirmed donations and notices. |
| Requester | Submit an emergency request for a verified hospital or propose a facility by city and area. Track verification, matches, invitations, active pledges, and units. Invite compatible donors, confirm completed donations, record externally arranged units, cancel an open request, and request an advisory review priority. |
| Hospital Verifier | Review blood requests and confirm pending donations for assigned, verified hospitals. Inspect request-linked audit entries within the same scope. An admin grants the assignment to an existing account. |
| Admin | Create hospitals, decide facility and eligible request reviews, assign or remove hospital verifiers, confirm donations, and inspect the global audit log. |
| Signed-in users | View the durable notification inbox, mark notices read, and request workflow guidance. Dashboard navigation adapts to the account and its operations access. |

For architecture, schema diagrams, and verification results, see [PROJECT_REPORT.md](PROJECT_REPORT.md). For rules to preserve when changing the project, see [PROJECT_MEMORY.md](PROJECT_MEMORY.md).

## Technology and version pins

| Component | Repository version or implementation |
| --- | --- |
| Backend SDK and target | .NET SDK `10.0.402` from `backend/global.json` with roll-forward disabled. All four projects target `net10.0`. |
| Backend architecture | ASP.NET Core 10 Minimal APIs and built-in SignalR, organized into Domain, Application, Infrastructure, and Api projects. |
| Authentication | `Microsoft.AspNetCore.Authentication.JwtBearer` `10.0.13`, ASP.NET Core `PasswordHasher<T>`, HS256 access tokens, and opaque rotating refresh tokens. |
| Persistence | SQL Server with `Microsoft.EntityFrameworkCore.SqlServer`, `Microsoft.EntityFrameworkCore.SqlServer.NetTopologySuite`, and EF design tooling at `10.0.15`. Local `dotnet-ef` pin is `10.0.15`. SQL Server itself has no repository version pin. The verified local engine was `17.0.1165.4`, Standard Developer Edition. |
| Android SDK and compiler | Compile and target API 37, minimum API 26, Java source and target compatibility 11. Kotlin uses AGP's built-in support. The AGP 9.5.3 POM declares Kotlin Gradle plugin `2.2.10`. |
| Build tooling | Gradle wrapper `9.6.0`, Android Gradle Plugin `9.5.3`, Gradle daemon JVM toolchain 25, and Foojay resolver convention `1.0.0`. |
| Android UI | XML Views and View Binding, Material Components `1.10.0` with a Material 3 DayNight theme, AppCompat `1.6.1`, Activity KTX `1.13.0`, AndroidX Core KTX `1.10.1`, and ConstraintLayout `2.1.4` in the catalog. |
| App state | AndroidX Lifecycle/ViewModel `2.11.0`, Kotlin Coroutines `1.11.0`, and a `StateFlow`-driven single-activity UI. |
| Android networking | Retrofit and Gson converter `3.0.0`, OkHttp `4.12.0`, and Microsoft SignalR Java client `10.0.15`. |
| Device security and maps | Android Keystore with AES-256-GCM, app-private `noBackupFilesDir`, and Android `ACTION_VIEW` with a `geo:` URI. |
| AI provider | Gemini REST `v1beta` `generateContent` from the backend. The code defaults to `gemini-3.8-flash` and accepts a `Gemini:Model` override. |
| Android testing | JUnit `4.13.2`, AndroidX Test JUnit extension `1.1.5`, and Espresso `3.5.1`. |

Version pins are maintained in the [Android version catalog](frontend/gradle/libs.versions.toml), [.NET SDK configuration](backend/global.json), and the backend project files. Android Studio owns the local SDK path in `frontend/local.properties`.

## Repository layout

```text
BloodLink/
├── README.md
├── PROJECT_REPORT.md
├── PROJECT_MEMORY.md
├── frontend/
│   ├── gradle/                         Wrapper and version catalog
│   ├── app/
│   │   ├── src/main/java/com/bloodlink/app/
│   │   │   ├── MainActivity.kt         Activity, rendering, permissions, and maps
│   │   │   ├── DonorViewModel.kt       State and workflows for all screens
│   │   │   ├── WorkflowUi.kt           Requester, operations, and guidance bindings
│   │   │   └── data/                   Retrofit, session storage, and SignalR
│   │   ├── src/main/res/               Layouts, themes, and network policy
│   │   ├── src/debug/                  Loopback network exceptions and permission
│   │   ├── src/test/                   JVM test
│   │   └── src/androidTest/            Auth theme and workflow smoke tests
│   └── gradlew.bat
└── backend/
    ├── BloodLink.sln
    ├── global.json
    ├── dotnet-tools.json
    └── src/
        ├── BloodLink.Domain/           Identity entities
        ├── BloodLink.Application/      Application-layer project boundary
        ├── BloodLink.Infrastructure/   SQL Server / EF model and migrations
        └── BloodLink.Api/              Minimal APIs, JWT, workers, SignalR, Gemini
```

## Local setup on Windows

### 1. Install the toolchain

Install .NET SDK `10.0.402`, a local SQL Server instance with Windows authentication or a dedicated development login, Android Studio, and Android SDK Platform 37. Install the emulator and an API 37 system image if using an AVD. The Gradle wrapper selects Gradle `9.6.0` and the project requests a Java 25 daemon. Use a compatible Gradle JDK in Android Studio. If the Android Studio bundled runtime exists at the default Windows path, `$env:JAVA_HOME = 'C:\Program Files\Android\Android Studio\jbr'` gives the wrapper a Java launcher from PowerShell.

### 2. Restore the backend and configure user-secrets

Run from `C:\Android\BloodLink\backend`. The example targets a new development database on a local named SQL Server instance. Substitute your actual local instance and database name. Trusting its certificate is a local-development setting.

```powershell
$api = '.\src\BloodLink.Api\BloodLink.Api.csproj'
$infra = '.\src\BloodLink.Infrastructure\BloodLink.Infrastructure.csproj'

dotnet --version
dotnet restore .\BloodLink.sln
dotnet tool restore --tool-manifest .\dotnet-tools.json
dotnet ef --version

$connection = 'Server=lpc:.\SQLSERVER;Database=BloodLinkDev;Integrated Security=True;TrustServerCertificate=True'
dotnet user-secrets set 'ConnectionStrings:DefaultConnection' $connection --project $api

$signingBytes = New-Object byte[] 48
$random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try { $random.GetBytes($signingBytes) } finally { $random.Dispose() }
dotnet user-secrets set 'Jwt:SigningKey' ([Convert]::ToBase64String($signingBytes)) --project $api
[Array]::Clear($signingBytes, 0, $signingBytes.Length)
```

The API's existing `UserSecretsId` binds this store to `BloodLink.Api`. For live AI in Development, set the key from your authorized Google project in the API process's environment or user-secrets. The example assumes `GEMINI_API_KEY` is populated in your private shell session.

```powershell
if ($env:GEMINI_API_KEY) {
    dotnet user-secrets set 'Gemini:ApiKey' $env:GEMINI_API_KEY --project $api
}
# Optional model and provider deadline settings
# dotnet user-secrets set 'Gemini:Model' 'gemini-3.5-flash-lite' --project $api
# dotnet user-secrets set 'Gemini:TimeoutSeconds' '12' --project $api
```

| Setting | Meaning |
| --- | --- |
| `ConnectionStrings:DefaultConnection` | SQL Server connection for EF Core and readiness. Use a named, approved database. |
| `Jwt:SigningKey` | Base64-encoded secret of at least 32 random bytes. Keep it stable when existing access tokens must remain valid. |
| `Gemini:ApiKey` | Optional backend-only key. With the key absent, the endpoints return rule-based results. |
| `Gemini:Model` | Optional provider model ID. Default `gemini-3.8-flash`. |
| `Gemini:TimeoutSeconds` | Provider call deadline. Default 8 seconds, bounded to 1–12. |
| `Requests:ReservationMinutes` | Pledge hold. Default 60 minutes, bounded to 1–1440 and limited by the request deadline. |

User-secrets are for local development. For deployment, use a managed secret store or process configuration keys such as `ConnectionStrings__DefaultConnection`, `Jwt__SigningKey`, and `Gemini__ApiKey`. Keep credentials out of Git, Gradle properties, and Android resources.

### 3. Apply the existing schema after approval

Check the configured SQL Server and database name before applying. The project requires explicit approval before any EF migration is generated or applied. The API does not migrate on startup. After approval for the named development database, apply the existing migration chain from `backend/`.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef migrations list --project $infra --startup-project $api -- --environment Development
dotnet ef database update 20261209144605_RequestVerification --project $infra --startup-project $api -- --environment Development
dotnet build .\BloodLink.sln
```

The existing migrations provide account roles, blood groups, and compatibility rows. Development startup applies pending migrations and seeds ten verified hospitals. Accounts are provisioned separately.

From the backend directory, run the following once against the configured database. Use a unique administrator password of 16–128 characters. The setup command creates `admin@bloodlink.pk` with the Admin role and exits. Public registration reserves this address for the setup command.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$password = Read-Host 'Set the system administrator password' -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
try {
    $env:BLOODLINK_SETUP_ADMIN_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    dotnet run --project $api --no-launch-profile -- --provision-admin
    if ($LASTEXITCODE -ne 0) { throw 'Administrator provisioning failed.' }
} finally {
    Remove-Item Env:BLOODLINK_SETUP_ADMIN_PASSWORD -ErrorAction SilentlyContinue
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    $password.Dispose()
}
```

1. Register a Requester and a Donor through Android Sign Up or `POST /api/auth/register`. Use distinct passwords and sign in with the registered email and password.
2. Sign in as the donor and complete the donor profile. Select Karachi and Stadium Road, allow location sharing and invitations, and set availability after entering the birth date and blood group.
3. Register the hospital verifier as a standard account. Sign in as the system administrator, open **Operations → Hospitals & staff**, choose **Aga Khan University Hospital**, and assign the account. The assignment grants hospital-scoped review and donation confirmation access.
4. Sign in as the requester, submit a compatible request at Aga Khan University Hospital, and review it from the verifier account. The requester can then open the tracker and find eligible matches.

Location selection uses an area centroid or the selected city's center when a landmark has no catalog entry. Seeded hospital campus locations were sourced from the [Survey of Pakistan](https://surveyofpakistan.gov.pk/SiteImage/Misc/GeoNames/Sindh/Karachi%20East.pdf), [Punjab Information Technology Board](https://pitb.gov.pk/system/files/Tender%20Doc-WiFi-%28DC-15%29-25-Mar-24.pdf), [OpenStreetMap](https://www.openstreetmap.org/copyright), and [GeoNames](https://www.geonames.org/7038315/shifa-international-hospital.html).

### 4. Run the API on port 5087

The checked-in launch profiles use HTTP 5199 and HTTPS 7242. Use an explicit loopback URL to align with Android's development port. Keep the API terminal open while testing.

```powershell
$api = '.\src\BloodLink.Api\BloodLink.Api.csproj'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project $api --no-launch-profile -- --urls http://127.0.0.1:5087
```

From a second terminal, check the process and its SQL connection.

```powershell
Invoke-RestMethod http://127.0.0.1:5087/health/live
Invoke-RestMethod http://127.0.0.1:5087/health/ready
```

Both return `{"status":"Healthy"}` when successful. Readiness confirms a SQL connection can open within five seconds. Use EF migration history to verify the schema itself. A missing JWT key can cause login or refresh to return HTTP 503 even if readiness passes.

### 5. Run Android on an emulator or device

1. Open `C:\Android\BloodLink\frontend` in Android Studio and sync the Gradle project. Select `app` and the debug variant.
2. On an emulator without a reverse mapping, set the `bloodlinkDebugApiUrl` Gradle property to `http://10.0.2.2:5087/`. The emulator uses `10.0.2.2` for the host loopback interface.
3. On a USB-connected device, run `adb reverse tcp:5087 tcp:5087` on the workstation and use the default `http://127.0.0.1:5087/` debug URL.
4. Run the app. On API 37, grant the debug app local-network access when prompted for loopback access. Donor location is optional and the OS location permission is requested only when using the capture action. An installed maps app handles navigation to the hospital.

```powershell
# From frontend/ with the emulator selected and no reverse mapping
.\gradlew.bat :app:assembleDebug :app:installDebug '-PbloodlinkDebugApiUrl=http://10.0.2.2:5087/'

# USB device via adb reverse
adb reverse tcp:5087 tcp:5087
.\gradlew.bat :app:installDebug
```

Debug cleartext is scoped to `10.0.2.2`, `127.0.0.1`, and `localhost`. For a remote device using a LAN or internet hostname, configure a reachable HTTPS endpoint and set `bloodlinkDebugApiUrl`. For release, supply a reachable HTTPS base URL with `-PbloodlinkReleaseApiUrl=https://your-api.example/`. The checked-in release fallback is `https://localhost/` and is suitable only if it resolves to an API reachable from that device. The app normalizes a trailing slash on base URLs.

## HTTP API reference

Send JSON request bodies where specified and `Authorization: Bearer <accessToken>` on authenticated routes. Numeric route IDs are 64-bit. Time fields use UTC ISO 8601. List endpoints that accept `limit` default to 25 and clamp to 1–100. Cursors are exclusive. The public auth POST routes share a per-IP limit of 30 requests per minute. Guidance and triage share a per-account limit of 12 per minute. HTTP 429 indicates a rate limit, 409 a state or idempotency conflict, and 404 commonly hides resources outside the caller's scope.

### Health and accounts

| Method and path | Access | Input and result |
| --- | --- | --- |
| `GET /` | Public | Basic service greeting. |
| `GET /health/live` | Public | Process liveness status. |
| `GET /health/ready` | Public | SQL connectivity status, or HTTP 503. |
| `POST /api/auth/register` | Public | `email`, `displayName`, `password` (12–128 characters), `role` (`Donor` or `Requester`). Returns account profile with HTTP 201. |
| `POST /api/auth/login` | Public | `email` and `password`. Returns `accessToken`, `refreshToken`, `tokenType`, and `expiresIn`. |
| `POST /api/auth/refresh` | Refresh token | `refreshToken`. Rotates it and returns a new token pair. Token reuse revokes the family. |
| `POST /api/auth/logout` | Refresh token | `refreshToken`. Revokes its family when recognized and returns HTTP 204. |
| `GET /api/auth/me` | Signed in | Current account ID, email, display name, and role codes. |

### Catalogs and hospital administration

| Method and path | Access | Input and result |
| --- | --- | --- |
| `GET /api/locations` | Signed in | Catalog of Pakistani cities and areas. |
| `GET /api/blood-groups` | Signed in | Seeded groups ordered by ID, with `abo` and `rhPositive`. |
| `GET /api/hospitals` | Signed in | Verified facility names and locations by city and area. Optional `q` searches name, city, or area. Use `afterId` and `limit`. |
| `GET /api/admin/users` | Admin | Searches user names and emails with `q`. |
| `PUT /api/admin/hospitals/{hospitalId}` | Admin | Edits an existing verified hospital. |
| `GET /api/admin/hospitals/{hospitalId}/verifiers` | Admin | Lists assigned staff. |
| `POST /api/admin/hospitals` | Admin | `name`, `city`, `area`, `latitude`, `longitude`, `isVerified`. Creates a facility and returns HTTP 201. Proposed facilities submitted with a request use the review flow instead. |
| `PUT /api/admin/hospitals/{hospitalId}/verifiers/{userId}` | Admin | Idempotently assign an active account to a verified hospital. Returns HTTP 204. |
| `DELETE /api/admin/hospitals/{hospitalId}/verifiers/{userId}` | Admin | Remove the assignment. Returns HTTP 204. |

### Donors and notifications

| Method and path | Access | Input and result |
| --- | --- | --- |
| `GET /api/donors/me` | Donor | Own profile and consented location if present. HTTP 404 before setup. |
| `PUT /api/donors/me` | Donor | Upsert blood group, birth date, city, area, radius (1–100 km), availability, alerts, optional last donation date, and location consent. With consent, GPS is optional. The API resolves the area or city center when GPS is absent. Returns age and cooldown eligibility, including the next eligible date and days remaining. |
| `GET /api/donors/me/requests` | Donor | Own invitations and response states. `beforeId` is a request ID. Supports `limit`. |
| `GET /api/donors/me/donations` | Donor | Own confirmed donations. `beforeId` is a donation ID. Supports `limit`. |
| `GET /api/notifications` | Signed in | Recipient-scoped inbox. Supports `beforeId`, `limit`, `unreadOnly`, and `priority` (`Normal` or `High`). Each row includes a notice and `readAtUtc`. |
| `GET /api/notifications/unread-count` | Recipient | Count used by the Android Inbox badge. |
| `PUT /api/notifications/read` | Recipient | Marks all current notices read. |
| `PUT /api/notifications/{notificationId}/read` | Recipient | Marks a notice read idempotently. Returns HTTP 204. |

### Requests and fulfillment

| Method and path | Access | Input and result |
| --- | --- | --- |
| `POST /api/requests` | Requester | `clientRequestId` (UUID), exactly one of `hospitalId` or `hospital`, `bloodGroupId`, `units` (1–100), `urgency` (`Normal`, `Urgent`, `Critical`), `requiredByUtc`, `contact`, optional `notes`. A hospital proposal requires name and city. An optional area or landmark improves the approximate location. GPS is optional for catalog cities. Returns 201, or 200 for an identical retry. |
| `GET /api/requests/mine` | Requester | Own requests with verification status. Uses `beforeId` and `limit`. |
| `GET /api/requests/{requestId}` | Owner, invited/responding donor, assigned verifier, or admin | Request detail. Elevated actors can see request contact, notes, and response list. A donor sees their response with hospital summary and approximate distance. The directions field is gated by an active accepted pledge. |
| `GET /api/requests/{requestId}/tracking` | Requester and owner | Hospital and verification state, matching availability, invitations, active pledges, confirmed and external units, response states, and allowed actions. |
| `GET /api/requests/{requestId}/matches` | Requester and owner | `limit`. Returns currently eligible, opted-in matches as opaque `donorReference` values and `distanceBand` labels. Requires an open request eligible for matching. |
| `POST /api/requests/{requestId}/invitations` | Requester and owner | `donorReferences` array of 1–50 protected references. Returns `invited` and `alreadyInvited` counts. |
| `POST /api/requests/{requestId}/response` | Invited donor | `accept` boolean. A valid acceptance reserves one unit. Returns HTTP 204. |
| `POST /api/requests/{requestId}/cancel` | Requester and owner | Cancels an open request and releases pending invitations and pledges. Returns HTTP 204. |
| `GET /api/donors/me/active-pledge` | Donor | Current pledge with hospital directions while active. |
| `POST /api/requests/{requestId}/withdraw` | Donor | Releases an accepted pledge before collection and notifies the requester. |
| `POST /api/requests/{requestId}/external-fulfillment` | Requester and owner | `totalExternalUnits` is the cumulative externally arranged count. Hospital and request verification are required. Returns the updated request. |
| `POST /api/requests/{requestId}/donations/{donorId}/confirm` | Owner, assigned verifier at a verified hospital, or admin | Send `{}` for server time, or provide optional `donatedAtUtc`. Confirms one unit from an active accepted pledge and returns the donation `id`. |

### Operations and AI

| Method and path | Access | Input and result |
| --- | --- | --- |
| `GET /api/operations/me` | Signed in | `isAdmin` and active verified `hospitalIds` for dashboard gating. |
| `GET /api/operations/verifications` | Admin or assigned verifier | Pending reviews ordered Critical, Urgent, then Normal, with the earliest deadline first within each priority. Admins review hospital proposals first. Admins and assigned verifiers can review requests at verified hospitals. |
| `POST /api/operations/verifications/{verificationId}/decision` | Admin for facility reviews, admin or assigned verifier for requests | `approve` boolean and `reason` (required on rejection, up to 500 characters). Request review requires a verified facility and an open request. Returns HTTP 204. |
| `GET /api/operations/donations/pending` | Admin or assigned verifier | Active accepted pledges in scope. Page with `beforeRequestId`, `beforeDonorId`, and `limit`. |
| `GET /api/operations/audit` | Admin or assigned verifier | `beforeId` and `limit`. Admin sees all entries. Verifiers see request-linked events in their hospital scope. |
| `POST /api/ai/guidance` | Signed in | `topic` is `DonorEligibility`, `NoDonorResponse`, `RequestTracking`, or `DonationConfirmation`. Returns `guidance` and `source`. |
| `POST /api/requests/{requestId}/triage` | Owner, admin, or assigned verifier | Uses stored request metadata. Returns `suggestedPriority` and `source` as a read-only administrative suggestion. |

### SignalR reference

| Contract | Definition |
| --- | --- |
| Hub URL | `/hubs/notifications`. SignalR clients can negotiate at `POST /hubs/notifications/negotiate`. |
| Authentication | Bearer access token. The hub maps `sub` to the recipient user ID and closes a connection at authentication expiry. Android uses an access token provider. |
| Server-to-client method | `NotificationReceived(message)`. The application defines no hub invocation methods for clients. |
| Message fields | `notificationId`, `type`, `requestId`, nullable `requestStatus`, `priority`, and `occurredAtUtc`. Types are `RequestInvited`, `DonorResponded`, `RequestStatusChanged`, `ReservationExpired`, and `DonationConfirmed`. |
| Recovery | Android reconnects while signed in and foregrounded, deduplicates by notice ID, and reloads affected views. Read `GET /api/notifications` for durable inbox history and fetch the relevant detail or tracking endpoint for current state. |

## Build and test commands

```powershell
# From backend/
dotnet build .\BloodLink.sln
dotnet test .\BloodLink.sln --no-build

# From frontend/
.\gradlew.bat :app:assembleDebug :app:testDebugUnitTest :app:assembleDebugAndroidTest
.\gradlew.bat :app:connectedDebugAndroidTest
```

The .NET solution currently contains no test project. The Android local unit suite has a sample assertion. The API 37 instrumentation includes app-context and Light/Dark auth checks. The donor and requester smoke tests expect disposable accounts supplied through `bloodlinkSmokeEmail` and `bloodlinkSmokePassword`. Run each class with the matching account display name (`Android Smoke` or `Requester Smoke`). The requester test also needs `bloodlinkSmokeRequestId` for its pending request. Use an isolated app ID with `-PbloodlinkIsolatedSmoke=true` and supply the credentials through instrumentation arguments for the selected class. API 37 local-network access must already be granted for automated sign-in against loopback. The tests skip backend workflows when required arguments are absent. An example for a prepared requester fixture follows.

```powershell
.\gradlew.bat :app:connectedDebugAndroidTest '-PbloodlinkIsolatedSmoke=true' `
    '-Pandroid.testInstrumentationRunnerArguments.class=com.bloodlink.app.RequesterWorkflowSmokeTest' `
    '-Pandroid.testInstrumentationRunnerArguments.bloodlinkSmokeEmail=requester@example.test' `
    '-Pandroid.testInstrumentationRunnerArguments.bloodlinkSmokePassword=TEST_ONLY_PASSWORD' `
    '-Pandroid.testInstrumentationRunnerArguments.bloodlinkSmokeRequestId=123'
```

The [verification summary](PROJECT_REPORT.md#testing-and-verification) records the previous disposable SQL Server run and live Gemini result.
