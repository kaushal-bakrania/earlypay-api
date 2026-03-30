# EarlyPayAPI

A backend API that figures out when your salary is about to land and lets you spend against it before it actually arrives.

The interesting problem here isn't the API itself — it's the salary detection. Given a raw stream of credit transactions, the system has to decide: is this recurring payment likely a salary, and is it reliable enough that we'd feel comfortable advancing money against it? That judgment call lives in `SalaryDetectionService` and drives everything else.

---

## What it does

1. **Salary detection** — analyses the last 6 months of settled credits, groups them by sender, and scores each sender on four dimensions. Senders above a 0.75 confidence score get a prediction saved: predicted amount and expected date.

2. **Early access** — if a prediction scores above 0.85 and the predicted date is within 3 days, the user can request an early access grant. `AvailableBalance` goes up immediately; `Balance` stays where it is until the real payment arrives.

3. **Settlement** — an hourly background job checks every active grant. If the real salary lands, the grant is settled and `Balance` catches up. If the deadline passes with no salary, the grant is reversed and the provisional credit is clawed back.

4. **Webhooks** — subscribers get notified when a grant is created, settled, or reversed. Delivery retries up to 3 times with exponential back-off and never blocks the main flow.

---

## The confidence scoring algorithm

This is the core of the project. For each group of payments from the same sender, four sub-scores are computed and weighted:

| Dimension | Weight | How it's measured |
|---|---|---|
| Amount consistency | 35% | Coefficient of variation (stddev / mean). A CV of 0 → 1.0; CV ≥ 0.2 → 0.0 |
| Day consistency | 30% | Stddev of the day-of-month. Stddev 0 → 1.0; stddev ≥ 5 days → 0.0 |
| Frequency | 20% | How close the mean gap between payments is to 30 days. Exactly 30 days → 1.0; ≥ 10 days off → 0.0 |
| Occurrence count | 15% | More payments = more confidence. Caps at 6 payments → 1.0 |

A sender that pays exactly the same amount on the same day every month would score 1.0. In practice, salaries score 0.85–0.95.

**Why these specific weights?** Amount consistency gets the most weight because a variable amount is a strong signal you're not looking at a salary — it could be a freelance client or an ad-hoc transfer. Day consistency matters a lot too because employers tend to pay on a fixed schedule. Frequency is weighted lower because some employers pay every 4 weeks rather than calendar-monthly, which would shift the mean gap and unfairly penalise them. Occurrence count just acts as a confidence floor — two data points isn't enough to trust a pattern.

**Predicted next payment**: amount is the median of past payments (resistant to outliers), date is last payment + mean interval.

**Thresholds**:
- `0.75` — minimum to save a prediction at all
- `0.85` — minimum to be eligible for early access

---

## The dual-balance model

Every account has two balance fields:

- **`Balance`** — settled funds only. Only moves when a real, confirmed transaction arrives.
- **`AvailableBalance`** — what the user can actually spend. Includes provisional early access credits.

When a grant is created: `AvailableBalance += grantedAmount`, `Balance` unchanged.
When the salary lands and the grant settles: `Balance += grantedAmount`.
When the deadline passes with no salary: `AvailableBalance -= grantedAmount` (clawed back).

This split means the UI can show "you have £4,300 available" while internally the system knows only £1,800 is settled — the rest is a bet on the incoming salary.

---

## Running it

### With Docker (easiest)

```bash
docker compose up --build
```

The API starts on `http://localhost:8080`. Migrations run automatically on startup — no manual setup needed.

| What | URL |
|---|---|
| Demo UI | http://localhost:8080 |
| Swagger | http://localhost:8080/api-docs |
| Hangfire dashboard | http://localhost:8080/hangfire |

Data is persisted in a Docker volume and survives restarts.

### Without Docker

You'll need .NET 10 SDK and a running PostgreSQL instance.

1. Update `appsettings.json` with your connection string and a real JWT secret (32+ characters).

2. Apply migrations:
   ```bash
   dotnet ef database update
   ```

3. Run:
   ```bash
   dotnet run
   ```

---

## Try the demo

The demo UI walks through the full flow step by step — create an account, seed salary history, run the detection algorithm, request an early access grant, then simulate the salary arriving and watch the balances reconcile.

If you'd rather use curl:

**1. Register and get a token:**
```bash
curl -X POST http://localhost:8080/api/auth/register \
  -H "Content-Type: application/json" \
  -d '{"email": "you@example.com", "password": "secret", "name": "Your Name"}'
```

**2. Seed 6 months of salary history:**
```bash
curl -X POST http://localhost:8080/api/demo/seed \
  -H "Authorization: Bearer <token>"
```

**3. Run salary analysis:**
```bash
curl -X POST http://localhost:8080/api/salary/analyse \
  -H "Authorization: Bearer <token>"
```

**4. Request an early access grant** (use the prediction ID from step 3):
```bash
curl -X POST http://localhost:8080/api/early-access/<predictionId> \
  -H "Authorization: Bearer <token>"
```

**5. Simulate payday and settle:**
```bash
curl -X POST http://localhost:8080/api/demo/simulate-payday \
  -H "Authorization: Bearer <token>"

curl -X POST http://localhost:8080/api/demo/run-settlement \
  -H "Authorization: Bearer <token>"
```

After settlement, `Balance` and `AvailableBalance` should converge.

---

## API reference

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/auth/register` | Create account |
| POST | `/api/auth/login` | Get JWT |
| GET | `/api/accounts` | View balances |
| PATCH | `/api/accounts/early-access` | Enable/disable early access |
| GET | `/api/transactions` | Transaction history (paginated) |
| POST | `/api/transactions` | Create a transaction |
| POST | `/api/salary/analyse` | Run salary detection |
| GET | `/api/salary/predictions` | View saved predictions |
| POST | `/api/early-access/{predictionId}` | Request early access grant |
| GET | `/api/early-access` | View all grants |

Full interactive docs at `/api-docs`.

---

## Stack

- **.NET 10** — Web API
- **PostgreSQL** via EF Core + Npgsql — decimal precision (18,4), enums stored as strings, composite index on `(AccountId, SenderReference)` for the salary detection query
- **Hangfire** — PostgreSQL-backed job queue for the hourly settlement worker
- **JWT Bearer** — HS256, `MapInboundClaims = false` to preserve the `sub` claim name
- **BCrypt** — password hashing at work factor 12
