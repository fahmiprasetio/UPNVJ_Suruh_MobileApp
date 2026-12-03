# UPNVJ Suruh

An errand and odd-job service for students at UPN Veteran Jakarta: a mobile app for
clients and runners, a web dashboard for admins, both on top of one REST API.

A client places an order, the system broadcasts the job to available runners, and the
first runner to accept it takes the work. Conversation, payment, and completion evidence
all stay attached to the order they belong to.

Clients and runners share a single app. The surface that opens is decided by the role in
use rather than by a separate build, and one account may hold both.

## Stack

- **Mobile:** Flutter, Dart, Riverpod for state, GoRouter for navigation
- **Admin dashboard:** React, TypeScript, Vite, Vitest
- **API:** ASP.NET Core on .NET 10, Entity Framework Core, SignalR
- **Database:** PostgreSQL
- **Auth:** JWT bearer tokens, NIM (or phone number) + password, new students verified by KTM photo (Tesseract OCR + admin approval)
- **Payments:** QRIS through a payment gateway, confirmed by webhook
- **Push notifications:** Firebase Cloud Messaging
- **Maps:** OpenStreetMap tiles via `flutter_map`, geocoding via Nominatim, driving
  distance via OSRM, all free and requiring no API key, used for the ride and drop off
  pickup point

## Service tracks

Six catalogued services: ride and drop off, food delivery, item delivery, moving out of a
boarding house, boarding house cleaning, and bathroom cleaning. Anything outside the list
goes through a free form request.

The split is not cosmetic. It is about who decides the price.

**Track A** covers services whose price follows from the form: ride and drop off, food
delivery, item delivery. The client sees the total before ordering, and the job is
broadcast as soon as it is paid.

**Track B** covers work that a form cannot price on its own, along with every free form
request, and it works like a ride-hailing bidding flow rather than a single centralized
quote. The client describes what they need and names a price they're willing to pay, and
the request broadcasts to every available runner. Any runner who's interested can either
accept the client's suggested price outright or submit a counter-offer of their own — an
order can have several offers pending at once, one per runner, and each runner negotiates
with the client in their own private thread, invisible to every other runner bidding on the
same request. The client can accept one offer, reject it, or ask for a recalculation with a
stated reason (which lands in that same private thread); accepting one offer immediately
closes every other pending offer on that order, and the winning runner is the one who does
the job — there's no separate hand-off to someone else afterward. Admin no longer sets
Track B prices at all; its role is purely monitoring and reconciliation now.

Prices never come from the client alone on either track — a client-suggested price on
Track B is just the opening bid, not a binding number, and the price that actually sticks
still only ever comes from a runner's offer the client accepts, computed and held server
side exactly as before.

## Order lifecycle

```mermaid
stateDiagram-v2
    [*] --> Request: Track B submitted, with a suggested price
    [*] --> AwaitingPayment: Track A placed

    Request --> Request: runners submit competing offers
    Request --> AwaitingPayment: client accepts one offer (the rest auto-close)
    Request --> Cancelled

    AwaitingPayment --> InProgress: Track B, quota of one already met by the winning bidder
    AwaitingPayment --> FindingRunner: Track A, or Track B still short of its runner quota
    FindingRunner --> InProgress: runner quota filled
    InProgress --> Done: runner closes with photo evidence

    AwaitingPayment --> Cancelled
    Done --> [*]
    Cancelled --> [*]
```

What moves an order out of `AwaitingPayment` is the gateway, not the screen and not the
client. There is no way for the app to declare itself paid.

A paid order cannot be cancelled through the cancel endpoint, because cancelling it means
money has to go back, and a refund should not happen as the side effect of one button.

Jobs that need more than one person stay broadcast until the quota is filled. On Track B,
the runner whose offer got accepted fills one slot the moment payment clears — no race
there, the client already chose them. Any slots still open after that (a multi-runner job
like a move-out needs more hands than the one who bid) get broadcast exactly like Track A,
and when two runners accept the same slot at the same moment, one wins and the other is
told the job was taken. That race is settled in the database, under a serializable
transaction with optimistic concurrency, rather than in the interface.

## Layout

This repository is intentionally a small monorepo: the mobile client, admin dashboard,
and API evolve together around the same domain and API contract.

```
mobile/
  android/, ios/, linux/, macos/, web/, windows/  Flutter platform runners
  assets/                                           app assets
  lib/
    core/                                            shared infrastructure/UI
      api/ config/ format/ notifikasi/ peta/ realtime/ router/ theme/
      providers/ widgets/
    domain/                                          models and business contracts
    data/                                            API and fake implementations
    features/                                       screens grouped by user capability
  test/                                             Flutter tests
web/
  src/auth/ inti/ komponen/ halaman/               React admin source
backend/
  src/UpnvjSuruh.Api/                              ASP.NET Core API
  tests/                                           API/integration tests
```

`mobile/build/`, `.dart_tool/`, `web/dist/`, and dependency caches are generated artifacts;
they are not source structure and should not be moved or committed. Feature-specific widgets
stay beside their feature, while reusable providers and widgets belong under `mobile/lib/core/`.
Domain models stay under `domain/` rather than being mixed into `core/`, so infrastructure and
business rules remain separated.

`backend/` belongs in this same repository. It contains the executable API, EF Core migrations,
authentication, authorization, business rules, and database integration—not merely Swagger.
Swagger is generated documentation and a development discovery surface at `/swagger`; it is
not a replacement for the backend source. Keeping all three surfaces together makes API changes,
mobile clients, admin UI, migrations, and CI reviewable in one change. Splitting the backend into
another repository would only be useful later if independent ownership, release cadence, or
access controls require it.

## Getting started

Requires Flutter 3.41 or newer, the .NET 10 SDK, and PostgreSQL.

### API

Secrets are not kept in the repository, so each machine sets them once through
`dotnet user-secrets`: the connection string, the JWT signing key, and the payment webhook
secret. The server refuses to start while any of them is missing, and says which, because
a failure at startup is far easier to trace than a failure on the first sign in.

```
cd backend/src/UpnvjSuruh.Api
dotnet user-secrets set "ConnectionStrings:Default" "<postgres connection string>"
dotnet user-secrets set "Jwt:SigningKey" "<random text, at least 32 characters>"
dotnet user-secrets set "Webhook:Secret" "<random text, at least 32 characters, different>"
dotnet ef database update
dotnet run
```

Swagger is served at `/swagger` in development only.

Push notifications are the one thing that stays optional in development. Without a
Firebase service account the server still runs, and every notification it would have sent
is written to the log instead, which is enough to see who would have been told what. To
send them for real, add the service account JSON from Firebase Console (Project settings,
Service accounts) as one more secret:

```
dotnet user-secrets set "Firebase:KredensialJson" "$(cat service-account.json)"
```

Outside development that secret is required, and the server refuses to start without it.
A production server that runs with the logging sender looks entirely healthy while never
sending a single notification, which is exactly the silent failure the feature exists to
prevent.

#### Student registration (NIM + KTM photo)

There are no one-time codes anywhere. Students register in the app with their name, NIM,
phone number (contact only, never verified), a password, and a photo of their student ID
card (KTM). The server checks the photo before accepting it: it must read as an UPNVJ KTM
and carry the same NIM that was typed. A photo that fails is rejected on the spot (422)
with the reason. One that passes is stored privately (Exif stripped, outside the public
media folder) and the account waits in the admin queue at **Verifikasi KTM** on the
dashboard, where an admin approves or rejects it within 1x24 hours. Only after approval can
the student sign in, with NIM + password. Admin accounts and older accounts without a NIM
sign in with their phone number + password. Becoming a runner still goes through the
interview and the role page.

The photo check uses the Tesseract OCR command line tool, installed once on the machine
that runs the API:

```
winget install UB-Mannheim.TesseractOCR
```

The server finds it on `PATH` or in the default install folder. Elsewhere, point to it:

```
dotnet user-secrets set "Ktm:Tesseract:Jalur" "D:/Tools/Tesseract-OCR/tesseract.exe"
```

> [!NOTE]
> Without Tesseract the API still starts, but registration answers 503 ("Pemeriksaan KTM
> sedang tidak tersedia") instead of accepting unchecked photos. Sign in for existing
> accounts is unaffected. KTM photos are kept under `backend/src/UpnvjSuruh.Api/berkas/ktm`
> by default (git-ignored); `Media:FolderKtm` moves them. The tests replace the OCR step
> with a stand-in, so CI does not need Tesseract.

#### First admin

Roles are only granted by an admin, so the first one comes from server configuration.
Point `Admin:NomorHpAwal` at an account that already registered, by NIM or phone number,
and restart the server: the account is approved and becomes an admin.

```
dotnet user-secrets set "Admin:NomorHpAwal" "<NIM or phone number>"
```

Staff without a KTM cannot register through the app. For them, also set a password, and the
server creates an admin account with that phone number when it starts:

```
dotnet user-secrets set "Admin:NomorHpAwal" "08xxxxxxxxxx"
dotnet user-secrets set "Admin:PasswordAwal" "<at least 8 characters>"
```

The same password is given to an older account that never had one (it used to sign in with
a one time code). A password that already exists is never overwritten.

#### Production host and reverse proxy

Production must set `AllowedHosts` to the public API host names explicitly. Use a semicolon
between multiple hosts; do not leave the value as `*` or blank. The API refuses to start
outside Development when this setting is missing or wildcarded, so a misconfigured deployment
fails closed instead of accepting arbitrary `Host` headers.

```text
AllowedHosts=api.example.test;api.example.com
```

When TLS terminates at a reverse proxy, configure the IP address that can directly connect
to the API. This makes the API trust `X-Forwarded-For` and `X-Forwarded-Proto` only from that
proxy, so HTTPS redirection and anonymous rate limits use the original request safely:

```text
Proxy__AlamatTepercaya__0=<reverse-proxy IP>
```

Do not use `0.0.0.0`, a public range, or a client address. Leave this setting unset when the
API receives TLS directly; forwarded headers are then ignored. If deployment uses multiple
proxy hops, terminate them into one explicitly trusted final proxy rather than widening the
trust list without a network review.

### App

The API address is supplied at build time rather than written into the source:

```
cd mobile
flutter pub get
flutter run --dart-define=API_BASE_URL=http://10.0.2.2:5059
```

`10.0.2.2` is how the Android emulator refers to localhost on the host machine, and it is
also the default. On a physical device, use the machine's address on the same network.

Push notifications need the Firebase project's identity too. There is no
`google-services.json` in this repository on purpose: the Gradle plugin that reads it
fails the build when the file is missing, which would stop anyone without a Firebase
project from building the app at all, CI included. The same four values are passed in
instead, and the app runs without notifications when they are absent:

```
flutter run   --dart-define=API_BASE_URL=http://10.0.2.2:5059   --dart-define=FIREBASE_PROJECT_ID=<project id>   --dart-define=FIREBASE_APP_ID=<android app id, 1:...:android:...>   --dart-define=FIREBASE_API_KEY=<android api key>   --dart-define=FIREBASE_SENDER_ID=<sender id, the project number>
```

All four come from the Android app entry in Firebase Console. They are not secrets: they
ship inside every APK, and what guards the project is the service account key on the
server, which never leaves it.

To work on screens without a server or a database:

```
flutter run --dart-define=SUMBER_DATA=tiruan
```

### Dashboard

```
cd web
npm install
npm run dev
```

The API address defaults to `http://localhost:5059` and is overridden with
`VITE_API_BASE_URL` when the server lives somewhere else. Admins sign in with their NIM or
phone number and password, like everyone else; an account simply needs the admin role.

### Android release

A release build needs its own keystore. The debug keystore that ships with Flutter is not
an option, since its key is public and identical on every machine. Until `key.properties`
exists, `flutter build apk --release` produces an unsigned APK that will not install, and
that is deliberate. See `mobile/android/key.properties.contoh`.

## Testing

```
cd mobile && flutter test
cd backend && dotnet test
cd web && npm run tes
```

The API tests start the application in process with their own configuration, so a run
gives the same result on any machine and does not depend on the secrets installed there.

Some of them create a throwaway PostgreSQL database and drop it afterwards. That is on
purpose: what those tests cover is exactly what an in memory provider does not have, and a
test that passes because the provider enforces nothing is worse than no test at all.

## Status

Working end to end across all three surfaces, each covered by its own suite: **692 backend
tests** (against a real Postgres instance, not an in-memory stand-in), **564 mobile tests**,
and **97 dashboard tests**. Every push runs all three on CI.

**Client and runner app.** Registration with NIM and a KTM photo (checked by OCR, then
approved by an admin) and sign in with NIM + password, all six catalogued services with their
own forms, Track B's multi-runner bidding from the runner's side (make an offer, withdraw
it, negotiate in a private thread) and the client's side (compare competing offers, accept
one, ask for a recalculation), payment, claiming broadcast jobs, releasing a job already
taken, order chat with unread badges, completion with photo evidence, runner earnings,
editing one's own profile, changing one's own phone number (confirmed with the password), requesting cancellation of a paid order, repeating a past order in one tap, and picking
a pickup and destination point on a map for ride and drop off, with the distance computed
from a real driving route rather than a straight line. The client also sees who their
runner is (name and phone, tappable to call) once one is assigned.

**Admin dashboard.** The KTM verification queue for new registrations (1x24 hour target,
overdue ones flagged), order monitoring with live updates, cancellation and refunds, role
management, account suspension and restoration with their own audit trails, tariff
settings, runner payout reconciliation, and the audit trail of every order status change.

**Live updates.** The SignalR hub is consumed on every surface now — the runner's incoming
jobs, the client's payment screen, order chat, and the admin dashboard all react without
polling.

**Push notifications.** A phone registers itself when someone signs in and is released
when they sign out. Payment clearing, a new job broadcast, a runner accepting, releasing,
or finishing, an offer being chosen, and a cancellation all reach the people they concern,
and never the person who caused them. Messages go out at high priority, which is the only
lever a server has against the battery savers that kill notifications on the phones
students actually carry.

Not built yet:

- **The WhatsApp fallback for critical status changes.** Push notifications now exist, but
  the plan's mitigation for its most critical risk has two halves, and this is the half
  that still waits on a decision: battery savers can silently kill an app's notifications,
  and WhatsApp's system-level standing is what the fallback borrows. It needs a messaging
  provider to be chosen first.
- **Proof that the notifications actually arrive.** Everything above is covered by tests,
  and no test can answer the question the risk is actually about. That takes a real handset
  with a real battery saver on it.
- Object storage for photo evidence, which starts to matter once there is more than one
  server. Exif metadata is already stripped from uploads, so a photo no longer carries the
  runner's GPS location wherever it is stored.
- The payment gateway itself, pending the partner's choice. The flow, the contracts, and
  the webhook are already in their real shape, and none of them depend on which provider is
  picked.
- An APK installed and run on a real handset. Release builds are produced and signed; what
  has not happened is someone holding the phone.
- A working settings screen. The screen itself exists (theme switch is live; the rest,
  notifications, language, etc., answer "coming soon" on purpose) but most of it is
  display only.
- Tests for the map picker and its two network calls (Nominatim, OSRM): the failure path
  ("fill it in manually" instead of a raw error) is untested, along with the settings
  screen and the client's profile tab.
