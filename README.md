# Ride Ledger

Expense and ride management for a biking club. Admins plan rides, keep the rider master list and pick each ride's accountant; the accountant logs the ride's expenses.

- **Front end:** Blazor WebAssembly (.NET 10), served free from GitHub Pages.
- **Back end:** Supabase free tier (Postgres + Auth). Row-level security in the database protects riders' phone numbers and blood groups.

Live site (once Pages is on): https://prasams.github.io/Ridersclub/

## Who can do what

| | Admin | Rider on the ride | Ride's accountant | Signed in, not on the ride |
|---|---|---|---|---|
| See the ride calendar | ✓ | ✓ | ✓ | ✓ |
| See the ride's rider sheet (phones, blood groups) | ✓ | ✓ | ✓ | – |
| See the ride's expenses | ✓ | ✓ | ✓ | – |
| Log, change or delete the ride's expenses | ✓ | – | ✓ | – |
| Plan rides, edit the master list, manage people | ✓ | – | – | – |

The first person to sign up becomes the admin. To add more admins, tick **Club admin** on a rider and give their email: when that person signs up with the same email and confirms it, their login is linked to the rider and gets the admin role. Everyone else starts as a member. Logins are linked to riders by matching email, or by hand on the **People** page; that link is how the app knows who is on a ride and who is its accountant.

## One-time setup

1. **Database.** In the Supabase dashboard open *SQL Editor > New query*, paste all of [`supabase/schema.sql`](supabase/schema.sql) and press *Run*. It is safe to run again: after pulling a new version, run the whole file again to upgrade.
2. **Auth redirect.** In *Authentication > URL Configuration* set *Site URL* to `https://prasams.github.io/Ridersclub/` and add `https://prasams.github.io/Ridersclub/**` under *Redirect URLs*. Sign-up confirmations and password resets link back there; if emails point at `localhost:3000`, this step was missed (that is Supabase's default).
3. **GitHub Pages.** Free GitHub accounts can only publish Pages from a **public** repository (a private one needs GitHub Pro). Make the repo public under *Settings > General > Danger Zone*, then under *Settings > Pages* set *Source* to **GitHub Actions**. Every push to `main` then builds and deploys the site. Nothing secret is in the repo: the Supabase publishable key is meant to be public, and the database rules are what protect the data.
4. **First login.** Open the site, choose *Create a login*, confirm the email, and you are the admin. Add riders, then ask club members to sign up and link each one on *People*.
5. **Optional:** once everyone has joined, turn off *Allow new users to sign up* in *Authentication > Sign In / Providers* so strangers can't create logins.

Never put the Supabase **service-role / secret** key in this app or this repo.

## Running locally

```bash
dotnet run --project src/RideLedger
```

Then add `http://localhost:5xxx/` (the port it prints) to Supabase's *Redirect URLs* if you want email links to come back to your machine.

Supabase settings live in `src/RideLedger/wwwroot/appsettings.json`.

## Layout

- `supabase/schema.sql` – tables, constraints, row-level security policies and the `save_ride` function.
- `src/RideLedger/Services` – a small Supabase Auth client (`AuthService`) and PostgREST client (`Db`) over plain `HttpClient`, no third-party SDK.
- `src/RideLedger/Pages` – Rides, ride detail (rider sheet + expenses), ride planner, master list, people, account.
- `.github/workflows/deploy.yml` – builds and deploys to GitHub Pages.
