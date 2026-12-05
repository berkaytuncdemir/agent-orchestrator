# Agent Orchestrator

[![CI](https://github.com/berkaytuncdemir/agent-orchestrator/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/berkaytuncdemir/agent-orchestrator/actions/workflows/ci.yml)
![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![React 18](https://img.shields.io/badge/React-18-149ECA?logo=react&logoColor=white)
![Tests](https://img.shields.io/badge/tests-75%20unit%20%2B%2030%20integration-2ea44f)
![Auth](https://img.shields.io/badge/auth-JWT%20%7C%20API%20key%20%7C%20RBAC-orange)

**An autonomous multi-agent workflow engine with a live, human-in-the-loop control room.**

You give it a complex goal, for example *"design the database schema for an e-commerce microservice architecture, analyse the security risks and document the API"*. An **Orchestrator** agent breaks the goal into a dependency-ordered plan. **Researcher** and **Architect** agents execute the tasks, and a **Critic** agent scores every output and sends weak work back for revision. Critical decisions pause for a human. Finally, the Orchestrator merges every approved output into one report.

Every thought, handoff, review, token and millisecond streams live to a React Flow canvas over SignalR.

![Live workflow canvas](docs/screenshots/live-canvas.png)

<p align="center">
  <img src="docs/screenshots/approval-modal.png" width="49%" alt="Human approval gate" />
  <img src="docs/screenshots/final-report.png" width="49%" alt="Final synthesized report" />
</p>
<p align="center">
  <img src="docs/screenshots/analytics.png" width="49%" alt="Token, cost and latency analytics" />
  <img src="docs/screenshots/history-drawer.png" width="49%" alt="Workflow history drawer" />
</p>

---

## Highlights

| | |
|---|---|
| **Clean Architecture** | Domain → Application → Infrastructure → API, with dependencies pointing inward only. The domain is plain C# with zero packages. The application layer sees the outside world only through ports (`IWorkflowRunRepository`, `IWorkflowQueue`, `ILlmProviderResolver`, …). |
| **Explicit state machines** | A generic, immutable, thread-safe `StateMachineDefinition<TState, TTrigger, TContext>` with guarded transitions drives both the `WorkflowRun` aggregate and each `AgentStep`. Status has a private setter and changes only through `Definition.Fire`, so an illegal transition is rejected at one place in the domain with an `InvalidStateTransitionException`. |
| **Circuit breaker on revision loops** | Critic ↔ worker loops are bounded twice: by a state-machine guard (`RevisionCount < MaxRevisions`) and by a domain invariant. When the budget runs out, a policy decides what happens: `AcceptLastOutput`, `EscalateToHuman` or `FailWorkflow`. |
| **Race-free human approval gate** | The engine opens an approval ticket *before* it publishes the paused state. A decision that arrives in the same millisecond as the pause event can never be lost. The API forwards decisions to the engine and never writes to the aggregate, so the engine stays its single owner. |
| **SignalR reconnect sync** | The client retries forever. On every (re)connect it re-joins its groups, fetches a REST snapshot plus `/messages?afterSequence=N`, and buffers live events during the catch-up before replaying them. An idempotent reducer plus a dedupe window mean a dropped connection, or a client reconnecting after a backend restart, converges to the persisted state without duplicates. Runs that were mid-execution during a backend restart are marked `Failed` by startup recovery; they do not resume. |
| **Structured outputs** | Every agent answers in a strict JSON schema (`execution_plan`, `agent_work_output`, `review_result`, `final_report`). Invalid responses are fed back to the model in a bounded repair loop. |
| **Hybrid LLM providers** | OpenAI and Anthropic are supported through runtime-settable API keys, which are kept in memory only: never persisted, logged or returned. Without keys, a realistic **Mock** provider simulates latency, token usage, Critic rejections and rich Markdown output, so the whole system runs offline. |
| **Durable and recoverable** | EF Core + SQLite with an optimistic concurrency token. Migrations and recovery of interrupted runs happen at startup, and graceful shutdown cancels in-flight runs cleanly. |
| **Secure by default** | JWT bearer and hashed API-key authentication, `Admin`/`Operator` role policies, a fallback policy that requires a signed-in caller everywhere, per-workflow ownership enforced in the application layer, SignalR token validation and per-user rate limits that cap LLM spend. |
| **Resilient persistence** | SQLite runs in WAL mode with a per-connection `busy_timeout`; lock contention that waiting cannot fix is replayed by an EF Core execution strategy with exponential back-off. Optimistic-concurrency conflicts are never blindly retried: they surface as `409` or are handed to the running engine, so no update is lost. |
| **CI on every push** | GitHub Actions builds with warnings as errors, runs all 105 tests, lints and builds the frontend, then builds the Docker images and smoke-tests the running stack through nginx. |

## Architecture

```mermaid
flowchart LR
    subgraph Browser
        UI["React 18 + React Flow<br/>canvas · terminal · analytics · history"]
    end

    subgraph web["web container (nginx)"]
        NGINX["static SPA<br/>reverse proxy /api /hubs /health"]
    end

    subgraph api["api container (ASP.NET Core 8)"]
        SEC["AuthN (JWT · API key)<br/>RBAC policies · rate limiter"]
        CTRL[REST controllers]
        HUB[SignalR WorkflowHub]
        SVC[WorkflowService]
        Q[("Channel queue")]
        W["Background worker<br/>N parallel slots"]
        ENG[WorkflowEngine]
        GATE[HumanApprovalGate]
        AG["Orchestrator · Researcher<br/>Architect · Critic"]
        INV["StructuredLlmInvoker<br/>schema + repair loop"]
        AGG["WorkflowRun aggregate<br/>state machines + circuit breaker"]
        DISP[DomainEventDispatcher]
    end

    LLM{{"ILlmProvider<br/>Mock · OpenAI · Anthropic"}}
    DB[("SQLite<br/>EF Core")]

    UI -- "HTTP" --> NGINX
    UI <-. "WebSocket" .-> NGINX
    NGINX --> SEC --> CTRL
    SEC -.-> HUB
    NGINX <-.-> HUB
    CTRL --> SVC
    SVC -- enqueue --> Q --> W --> ENG
    SVC -- "approve / revise / abort" --> GATE --> ENG
    ENG --> AG --> INV --> LLM
    ENG --> AGG --> DB
    ENG -- "after commit" --> DISP --> HUB
```

### Workflow lifecycle

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Planning
    Planning --> Running: plan accepted
    Running --> AwaitingApproval: human gate
    AwaitingApproval --> Running: approved / revised
    Running --> Synthesizing: all tasks done
    Synthesizing --> Completed
    Running --> Failed
    AwaitingApproval --> Cancelled: abort / cancel
    Running --> Cancelled: cancel
```

Agent steps have their own machine (`Idle → Thinking → Reviewing → Completed`, with `Reviewing → Thinking` revision edges, an `AwaitingApproval` state and `Failed`/`Skipped` exits). That machine drives the node states and animations on the canvas.

The full design document lives in [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md), in Turkish. It covers the data model, sequence diagrams, schemas and the event contract.

## Tech stack

| Layer | Technology |
|---|---|
| Backend | .NET 8, ASP.NET Core, EF Core 8 + SQLite, SignalR, `System.Threading.Channels`, `BackgroundService` |
| Security | ASP.NET Core authentication (JWT bearer + custom API-key handler), policy-based authorization, `System.Threading.RateLimiting` |
| Quality | `TreatWarningsAsErrors`, .NET analyzers, nullable reference types, xUnit (75 unit + 30 integration tests) |
| Frontend | React 18, TypeScript (strict), Vite, Tailwind CSS, `@xyflow/react`, Recharts, Lucide, `@microsoft/signalr`, react-markdown |
| Frontend quality | ESLint `strictTypeChecked` + react-hooks, Prettier |
| Delivery | Multi-stage Dockerfiles, nginx reverse proxy with WebSocket upgrade, Docker Compose with health-gated startup, GitHub Actions CI |

## Quick start: Docker (one command)

Requirements: Docker with Compose v2.

```bash
cp .env.example .env          # optional: add API keys or tune the knobs
docker compose up --build
```

Then open **http://localhost:8080**.

- The UI is served by nginx, which proxies `/api`, `/health` and the `/hubs` WebSocket to the API container on the same origin, so there is no CORS.
- The API is also reachable directly on **http://localhost:5080**, bound to this machine only, with a health check at `/health`.
- The stack starts in **demo mode**: the UI signs you in as a demo `Operator` automatically, and the session menu in the top-right corner switches to `Admin` with one click. Set `AUTH_DEMO_TOKENS=false` for anything other than a demo.
- The web container starts only after the API reports healthy.
- SQLite data persists in the `orchestrator-data` volume. `docker compose down -v` wipes it.

With no API keys, every workflow runs on the Mock provider. For snappier demos, set `MOCK_LATENCY_MULTIPLIER=0.2` in `.env`.

## Running locally (without Docker)

Requirements: .NET SDK 8.0.100+ and Node.js 20+ (22 recommended).

```bash
# 1. Backend: http://localhost:5080 (Swagger UI at /swagger in Development)
dotnet run --project src/AgentOrchestrator.Api

# 2. Frontend, in a second terminal: http://localhost:5173
cd web
npm ci
npm run dev
```

In Development the API enables demo tokens, so the UI signs in by itself. The Vite dev server proxies `/api`, `/health` and `/hubs` (including WebSockets) to `http://localhost:5080`. To use another backend address, set `VITE_API_PROXY_TARGET`. The SQLite file is created on first start at `data/orchestrator.db`, relative to the directory you run the command from. Migrations apply automatically.

## Using it

1. Type a goal into the top bar, pick a provider (Mock, OpenAI or Anthropic), then press **Başlat** (Start).
2. Watch the canvas. Nodes glow while they think, Critic reviews stack under each task, and the dashed amber edges are revision loops.
3. When a step needs a human, the **approval modal** opens with the output and the Critic's latest score. The options are **Onayla** (approve), **Revize iste** (request a revision, with mandatory feedback) or **Durdur** (abort). Press Esc to decide later. The pulsing status pill reopens the modal.
4. The bottom dock has two tabs:
   - **Terminal**: a live, timestamped event log filterable by role and message type (thought, handoff, output, review, warning, circuit-breaker, …), with search and follow mode.
   - **Analitik**: token, cost and latency tiles, plus per-role and per-step charts. Clicking a bar selects its step.
5. The **☰ menu** opens the history drawer. Every past run in SQLite can be filtered by status, searched, and restored onto the canvas with its full report.

6. The **session pill** in the top-right corner shows who you are and your role. It switches between the demo `Operator` and `Admin`, signs out, or signs in with a pasted access token. Runs owned by someone else show a lock instead of the decision buttons.

Once the dashboard has loaded, its interface is in Turkish.

## Security model

<p align="center">
  <img src="docs/screenshots/session-popover.png" width="49%" alt="Session menu with demo role switch" />
  <img src="docs/screenshots/ownership-lock.png" width="49%" alt="Approval locked for a run owned by another user" />
</p>

**Authentication.** Every request goes through one policy scheme that picks the handler:
- **JWT bearer** (HS256) is used by default. Tokens carry `sub`, `name`, `role` and `auth_method`, and are validated for issuer, audience, lifetime and algorithm, with 30 s of clock skew.
- **API keys** are used when an `X-Api-Key` header is present, for machine clients such as CI or scripts. Only SHA-256 digests are configured, and they are compared in constant time.
- **SignalR**: browsers cannot set headers on WebSockets, so the hub reads the token from `access_token`, on `/hubs` only. nginx logs paths without query strings, so tokens never reach log files.
- **Signing key**: set `Auth__Jwt__SigningKey` (at least 32 bytes, checked at startup). Without it, a 512-bit key is generated once into the data volume with `0600` permissions, so tokens survive restarts.
- **Demo tokens**: `POST /api/auth/demo-token` issues a token for a chosen role without a password. It exists for local development and demos, is off unless `Auth__DemoTokens__Enabled=true`, and answers `404` otherwise.

**Authorization.**

| Capability | Operator | Admin |
|---|:---:|:---:|
| View workflows, messages, metrics, the live hub | ✓ | ✓ |
| Start workflows | ✓ | ✓ |
| Approve, revise, abort or cancel **their own** workflows | ✓ | ✓ |
| Steer **any** workflow | | ✓ |
| Set or clear provider API keys (`PUT/DELETE /api/providers/{p}/api-key`) | | ✓ |

- Role checks are ASP.NET Core authorization policies. A **fallback policy** makes every endpoint without explicit metadata require a signed-in caller, so a forgotten attribute fails closed.
- Ownership (`WorkflowRun.CreatedBy`) is a domain rule, `CanBeSteeredBy`, enforced in the application service through an `ICurrentUser` port. Its violations return `403` ProblemDetails.
- Anonymous requests receive `401` with `WWW-Authenticate: Bearer`.

**Rate limiting.** Uses the built-in ASP.NET Core rate limiter, partitioned per signed-in user and per IP for anonymous calls:

| Policy | Applies to | Default |
|---|---|---|
| `workflow-create` (sliding window) | `POST /api/workflows`, the LLM cost lever | 10 / minute |
| `api` (fixed window) | all other REST endpoints | 300 / minute |
| `auth` (fixed window, per IP) | `/api/auth/config`, `/api/auth/demo-token` | 20 / minute |

Rejected calls get `429` ProblemDetails with `Retry-After`. Behind nginx, `ReverseProxy__TrustForwardedHeaders` makes the limiter see the real client IP; it trusts one hop, and the API port is bound to localhost so that header cannot be spoofed from outside.

**Concurrency and data integrity.**
- **Approval races.** Duplicate approvals of the same step resolve one `TaskCompletionSource` atomically: exactly one request gets `202` and the others get a clean `409`. An approval racing a cancellation ends in a single terminal state.
- **SQLite contention.** WAL mode, `busy_timeout` (5 s by default) and `synchronous=NORMAL` are applied on every connection. `SqliteRetryingExecutionStrategy` replays `SQLITE_BUSY` / `SQLITE_LOCKED` failures that waiting alone cannot fix, with exponential back-off and jitter.
- **Optimistic concurrency.** The persistence adapter translates `DbUpdateConcurrencyException` into the application's `ConcurrencyConflictException`, which maps to `409`. A cancel that loses the race to the worker is handed to the running engine instead of overwriting newer state. The engine keeps the stored state when it loses a write race.

## Configuration

Every setting can be supplied as an environment variable. In Docker, the most useful ones are wired through `.env`.

| Setting | Environment variable | `.env` key | Default |
|---|---|---|---|
| OpenAI API key | `Llm__OpenAI__ApiKey` | `OPENAI_API_KEY` | empty, falls back to Mock |
| Anthropic API key | `Llm__Anthropic__ApiKey` | `ANTHROPIC_API_KEY` | empty, falls back to Mock |
| Mock latency multiplier | `Llm__Mock__LatencyMultiplier` | `MOCK_LATENCY_MULTIPLIER` | `1.0` |
| Mock Critic rejection rate | `Llm__Mock__CriticRejectionRate` | – | `0.35` |
| Parallel workflows | `Worker__MaxConcurrency` | `WORKER_MAX_CONCURRENCY` | `2` |
| SQLite connection | `ConnectionStrings__Orchestrator` | – | `Data Source=data/orchestrator.db` (`/app/data/…` in Docker) |
| Migrate / recover on start | `Database__MigrateOnStartup`, `Database__RecoverOnStartup` | – | `true` |
| CORS origins (local dev) | `Cors__AllowedOrigins__0` | – | `http://localhost:5173` |
| Demo tokens | `Auth__DemoTokens__Enabled` | `AUTH_DEMO_TOKENS` | `false` (`true` in Development and in `docker-compose.yml`) |
| JWT signing key | `Auth__Jwt__SigningKey` | `JWT_SIGNING_KEY` | empty: generated into `data/jwt-signing.key` |
| JWT lifetime / issuer / audience | `Auth__Jwt__TokenLifetime`, `Auth__Jwt__Issuer`, `Auth__Jwt__Audience` | – | `08:00:00`, `agent-orchestrator` |
| API keys (machine clients) | `Auth__ApiKeys__0__Name`, `__Role`, `__KeySha256` | – | none |
| Workflow creations per user | `RateLimiting__WorkflowCreatesPerMinute` | `RATE_LIMIT_WORKFLOWS_PER_MINUTE` | `10` |
| REST calls per user | `RateLimiting__ApiPermitsPerMinute` | `RATE_LIMIT_API_PER_MINUTE` | `300` |
| SQLite busy timeout / retries | `Database__BusyTimeoutMs`, `Database__MaxRetryCount`, `Database__MaxRetryDelay` | – | `5000`, `6`, `00:00:02` |
| Host ports | – | `WEB_PORT`, `API_PORT` | `8080`, `5080` |

LLM provider keys can also be set at runtime by an Admin with `PUT /api/providers/{OpenAI|Anthropic}/api-key`, and removed with `DELETE`. They are held in memory only.

To add a machine API key, store only its SHA-256 digest:

```bash
key=$(openssl rand -base64 32)
echo -n "$key" | sha256sum | cut -d' ' -f1   # → Auth__ApiKeys__0__KeySha256
curl -H "X-Api-Key: $key" http://localhost:5080/api/auth/me
```

## API reference

| Endpoint | Access | Description |
|---|---|---|
| `GET /api/auth/config` | anonymous | Whether demo tokens are enabled, and the roles |
| `POST /api/auth/demo-token` | anonymous (demo mode) | `{ role, name? }` → `{ accessToken, expiresAtUtc, user }` |
| `GET /api/auth/me` | Operator | The authenticated caller |
| `POST /api/workflows` | Operator | Create and enqueue a workflow (201 + `Location`); rate-limited |
| `GET /api/workflows?page&pageSize&status` | Operator | Paged history, including each run's owner (`createdBy`) |
| `GET /api/workflows/{id}` | Operator | Snapshot including all steps |
| `GET /api/workflows/{id}/messages?afterSequence&limit` | Operator | Event log and reconnect catch-up |
| `GET /api/workflows/{id}/metrics` | Operator | Tokens, cost and latency by role and step |
| `POST /api/workflows/{id}/approvals` | owner or Admin | `Approve` / `Revise` (+ feedback) / `Abort` (202) |
| `POST /api/workflows/{id}/cancel` | owner or Admin | Cancel a running or paused workflow (202) |
| `GET /api/providers` | Operator | Provider configuration status |
| `PUT` / `DELETE /api/providers/{provider}/api-key` | Admin | Set or clear a runtime LLM key |
| `GET /health` | anonymous | Health check, including the database |
| `/hubs/workflows` | Operator | SignalR hub (`?access_token=` for WebSockets): `SubscribeToWorkflow(id)`, `SubscribeToAll()`; client method `WorkflowEvent` |

Errors are returned as RFC 9457 `ProblemDetails`, including `401`, `403`, `409` and `429`.

Realtime event types:
- `workflow.created`, `workflow.status_changed`
- `step.created`, `step.status_changed`
- `message.recorded`
- `telemetry.token_usage`
- `approval.requested`, `approval.resolved`
- `circuit_breaker.tripped`

## Tests and quality gates

```bash
dotnet build -c Release      # 0 warnings (TreatWarningsAsErrors)
dotnet test                  # 75 unit + 30 integration tests

cd web
npm run lint                 # ESLint strictTypeChecked, 0 problems
npm run build                # tsc -b + vite build
```

- **Unit tests** cover:
  - The state machines and domain invariants.
  - Schema parsing and the repair loop.
  - The engine end to end on the real DI graph with in-memory ports: happy path, Critic revision loops, both circuit-breaker policies, human revise and approve, abort, cancel while paused, and approval timeout.
- **Integration tests** boot the real API through `WebApplicationFactory`, with a real SQLite file, the channel queue, the background worker and SignalR. They cover:
  - The full approved flow and human revisions.
  - ProblemDetails, CORS and runtime API keys.
  - The concurrency token, crash recovery and a circuit-breaker trip.
  - The SignalR event stream, with an authenticated connection.
  - **Security**: `401` for anonymous calls (REST and hub negotiate), and rejection of forged, expired and malformed tokens. Also: Operators get `403` on provider keys and on other users' workflows while Admins may act on them, demo tokens work only when enabled, API keys are checked by hash, and the per-user rate limit returns `429` with `Retry-After`.
  - **Race conditions**: 8 simultaneous approvals of one step yield exactly one `202`; an approval racing a cancel ends in one consistent terminal state (repeated three times).
  - **SQLite contention**: a write waits on a database locked by another connection instead of failing, 30 parallel writers never surface `SQLITE_BUSY`, and the unit of work translates version conflicts into application errors.

GitHub Actions ([`.github/workflows/ci.yml`](.github/workflows/ci.yml)) runs on every push and pull request, with three jobs:
- **backend**: restore, Release build with warnings as errors, and all tests, with TRX results uploaded.
- **frontend**: `npm ci`, lint and build.
- **docker**: `docker compose build`, `up --wait`, then a smoke test through nginx that checks health, `401` without a token, a demo sign-in, `403` for an Operator on provider keys, and a workflow that runs to its first approval.

## Design decisions

Architecture Decision Records in [`docs/adr/`](docs/adr/) (see also [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md)):

- [ADR 001: One immutable, generic state machine definition at the domain layer](docs/adr/001-immutable-generic-state-machine.md)
- [ADR 002: Race-free human approval gate](docs/adr/002-race-free-human-approval-gate.md)
- [ADR 003: SQLite in WAL mode with optimistic concurrency, and SignalR catch-up sync](docs/adr/003-sqlite-wal-and-signalr-catchup-sync.md)

## Project structure

```text
agent-orchestrator/
├── src/
│   ├── AgentOrchestrator.Domain/          # aggregates, state machines, value objects, domain events
│   ├── AgentOrchestrator.Application/     # engine, agents, prompts, JSON schemas, approval gate, ports
│   ├── AgentOrchestrator.Infrastructure/  # EF Core/SQLite, OpenAI/Anthropic/Mock providers, queue, worker
│   └── AgentOrchestrator.Api/             # controllers, SignalR hub, Security/ (auth, RBAC), rate limiting, Dockerfile
├── tests/
│   ├── AgentOrchestrator.UnitTests/
│   └── AgentOrchestrator.IntegrationTests/
├── web/                                   # React app, nginx.conf, Dockerfile
│   └── src/
│       ├── api/                           # typed REST client + backend contract
│       ├── auth/session.ts                # access token store, demo sign-in, silent renewal after 401
│       ├── hooks/useWorkflowHub.ts        # SignalR connection, reconnect and catch-up sync
│       ├── state/workflowReducer.ts       # idempotent event projection
│       ├── lib/                           # role palette, formatting, review parsing, analytics
│       └── components/
│           ├── canvas/                    # React Flow canvas, agent nodes, animated edges
│           ├── panels/                    # terminal, analytics, resizable bottom dock
│           ├── approval/                  # approval modal and decision controls
│           ├── inspector/                 # step inspector
│           └── layout/                    # top bar, session indicator, history drawer
├── docs/
│   ├── ARCHITECTURE.md
│   └── screenshots/
├── .github/workflows/ci.yml               # build, test, lint, Docker smoke test
├── docker-compose.yml
└── .env.example
```

## License

[MIT](LICENSE) © 2026 İbrahim Berkay Tunçdemir
