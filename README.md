# Agent Orchestrator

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
| **Explicit state machines** | A generic, immutable, thread-safe `StateMachineDefinition<TState, TTrigger, TContext>` with guarded transitions drives both the `WorkflowRun` aggregate and each `AgentStep`. Illegal transitions are impossible rather than merely discouraged. |
| **Circuit breaker on revision loops** | Critic ↔ worker loops are bounded twice: by a state-machine guard (`RevisionCount < MaxRevisions`) and by a domain invariant. When the budget runs out, a policy decides what happens: `AcceptLastOutput`, `EscalateToHuman` or `FailWorkflow`. |
| **Race-free human approval gate** | The engine opens an approval ticket *before* it publishes the paused state. A decision that arrives in the same millisecond as the pause event can never be lost. The API forwards decisions to the engine and never writes to the aggregate, so the engine stays its single owner. |
| **SignalR reconnect sync** | The client retries forever. On every (re)connect it re-joins its groups, fetches a REST snapshot plus `/messages?afterSequence=N`, and buffers live events during the catch-up before replaying them. An idempotent reducer plus a dedupe window mean a backend restart in the middle of a run is invisible to the user. |
| **Structured outputs** | Every agent answers in a strict JSON schema (`execution_plan`, `agent_work_output`, `review_result`, `final_report`). Invalid responses are fed back to the model in a bounded repair loop. |
| **Hybrid LLM providers** | OpenAI and Anthropic are supported through runtime-settable API keys, which are kept in memory only: never persisted, logged or returned. Without keys, a realistic **Mock** provider simulates latency, token usage, Critic rejections and rich Markdown output, so the whole system runs offline. |
| **Durable and recoverable** | EF Core + SQLite with an optimistic concurrency token. Migrations and recovery of interrupted runs happen at startup, and graceful shutdown cancels in-flight runs cleanly. |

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
    NGINX --> CTRL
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
| Quality | `TreatWarningsAsErrors`, .NET analyzers, nullable reference types, xUnit (67 unit + 11 integration tests) |
| Frontend | React 18, TypeScript (strict), Vite, Tailwind CSS, `@xyflow/react`, Recharts, Lucide, `@microsoft/signalr`, react-markdown |
| Frontend quality | ESLint `strictTypeChecked` + react-hooks, Prettier |
| Delivery | Multi-stage Dockerfiles, nginx reverse proxy with WebSocket upgrade, Docker Compose with health-gated startup |

## Quick start: Docker (one command)

Requirements: Docker with Compose v2.

```bash
cp .env.example .env          # optional: add API keys or tune the knobs
docker compose up --build
```

Then open **http://localhost:8080**.

- The UI is served by nginx, which proxies `/api`, `/health` and the `/hubs` WebSocket to the API container on the same origin, so there is no CORS.
- The API is also exposed directly on **http://localhost:5080**, with a health check at `/health`.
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

The Vite dev server proxies `/api`, `/health` and `/hubs` (including WebSockets) to `http://localhost:5080`. To use another backend address, set `VITE_API_PROXY_TARGET`. The SQLite file is created on first start at `data/orchestrator.db`, relative to the directory you run the command from. Migrations apply automatically.

## Using it

1. Type a goal into the top bar, pick a provider (Mock, OpenAI or Anthropic), then press **Başlat** (Start).
2. Watch the canvas. Nodes glow while they think, Critic reviews stack under each task, and the dashed amber edges are revision loops.
3. When a step needs a human, the **approval modal** opens with the output and the Critic's latest score. The options are **Onayla** (approve), **Revize iste** (request a revision, with mandatory feedback) or **Durdur** (abort). Press Esc to decide later. The pulsing status pill reopens the modal.
4. The bottom dock has two tabs:
   - **Terminal**: a live, timestamped event log filterable by role and message type (thought, handoff, output, review, warning, circuit-breaker, …), with search and follow mode.
   - **Analitik**: token, cost and latency tiles, plus per-role and per-step charts. Clicking a bar selects its step.
5. The **☰ menu** opens the history drawer. Every past run in SQLite can be filtered by status, searched, and restored onto the canvas with its full report.

Once the dashboard has loaded, its interface is in Turkish.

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
| Host ports | – | `WEB_PORT`, `API_PORT` | `8080`, `5080` |

API keys can also be set at runtime with `PUT /api/providers/{OpenAI|Anthropic}/api-key` and removed with `DELETE`. They are held in memory only.

## API reference

| Endpoint | Description |
|---|---|
| `POST /api/workflows` | Create and enqueue a workflow (201 + `Location`) |
| `GET /api/workflows?page&pageSize&status` | Paged history |
| `GET /api/workflows/{id}` | Snapshot including all steps |
| `GET /api/workflows/{id}/messages?afterSequence&limit` | Event log and reconnect catch-up |
| `GET /api/workflows/{id}/metrics` | Tokens, cost and latency by role and step |
| `POST /api/workflows/{id}/approvals` | `Approve` / `Revise` (+ feedback) / `Abort` (202) |
| `POST /api/workflows/{id}/cancel` | Cancel a running or paused workflow (202) |
| `GET /api/providers` | Provider configuration status |
| `GET /health` | Health check, including the database |
| `/hubs/workflows` | SignalR hub: `SubscribeToWorkflow(id)`, `SubscribeToAll()`; client method `WorkflowEvent` |

Errors are returned as RFC 7807 `ProblemDetails`.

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
dotnet test                  # 67 unit + 11 integration tests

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
  - The SignalR event stream.

## Project structure

```text
agent-orchestrator/
├── src/
│   ├── AgentOrchestrator.Domain/          # aggregates, state machines, value objects, domain events
│   ├── AgentOrchestrator.Application/     # engine, agents, prompts, JSON schemas, approval gate, ports
│   ├── AgentOrchestrator.Infrastructure/  # EF Core/SQLite, OpenAI/Anthropic/Mock providers, queue, worker
│   └── AgentOrchestrator.Api/             # controllers, SignalR hub, ProblemDetails, Dockerfile
├── tests/
│   ├── AgentOrchestrator.UnitTests/
│   └── AgentOrchestrator.IntegrationTests/
├── web/                                   # React app, nginx.conf, Dockerfile
│   └── src/
│       ├── api/                           # typed REST client + backend contract
│       ├── hooks/useWorkflowHub.ts        # SignalR connection, reconnect and catch-up sync
│       ├── state/workflowReducer.ts       # idempotent event projection
│       ├── lib/                           # role palette, formatting, review parsing, analytics
│       └── components/
│           ├── canvas/                    # React Flow canvas, agent nodes, animated edges
│           ├── panels/                    # terminal, analytics, resizable bottom dock
│           ├── approval/                  # approval modal and decision controls
│           ├── inspector/                 # step inspector
│           └── layout/                    # top bar, history drawer
├── docs/
│   ├── ARCHITECTURE.md
│   └── screenshots/
├── docker-compose.yml
└── .env.example
```
