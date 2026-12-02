# Mimari: Çok Ajanlı Otonom İş Akışı ve Görev Orkestratörü

> Durum: **Faz 5 tamamlandı.** Backend, React arayüzü (canlı kanvas, terminal, analitik, geçmiş, onay modalı), tek komutla Docker kurulumu, kimlik doğrulama / RBAC / hız sınırlama, SQLite dayanıklılığı ve GitHub Actions CI. İngilizce tanıtım için kökteki [`README.md`](../README.md) dosyasına bakın.

## 1. Sistem özeti

Kullanıcı karmaşık bir hedef girer. **Orchestrator** ajanı hedefi bağımlılık sıralı bir göreve böler, **Researcher** ve **Architect** ajanları görevleri yürütür, **Critic** her çıktıyı inceler ve gerekirse revizyona geri gönderir. Revizyon döngüsü bir **devre kesici (circuit breaker)** ile sınırlanır. Mimari kararlar gibi kritik adımlarda iş akışı **insan onayı** için durur. En sonda Orchestrator tüm çıktıları tek bir nihai rapora birleştirir.

```mermaid
flowchart LR
    UI[React Flow Dashboard] -- REST --> API[ASP.NET Core API]
    UI <-- SignalR events --> HUB[WorkflowHub]
    API --> SVC[WorkflowService]
    SVC -- enqueue --> Q[(Channel queue)]
    Q --> W[Background worker] --> ENG[WorkflowEngine]
    ENG --> AG[Orchestrator / Researcher / Architect / Critic]
    AG --> INV[StructuredLlmInvoker] --> LLM{{ILlmProvider<br/>Mock · OpenAI · Anthropic}}
    ENG --> AGG[WorkflowRun aggregate] --> DB[(SQLite · EF Core)]
    ENG --> DISP[DomainEventDispatcher] --> HUB
    SVC -- human decision --> GATE[HumanApprovalGate] --> ENG
```

## 2. Katmanlar (Clean Architecture)

| Katman | Sorumluluk | Bağımlılık |
|---|---|---|
| **Domain** | `WorkflowRun` aggregate'i, `AgentStep`, `AgentMessage`, değer nesneleri, iki durum makinesi, domain olayları. Saf C#, hiçbir paket yok. | — |
| **Application** | Orkestrasyon motoru, ajanlar, prompt kütüphanesi, JSON şemaları (structured outputs), insan onayı kapısı, kullanım senaryoları (`IWorkflowService`), gerçek zamanlı olay sözleşmesi, port arayüzleri. | Domain |
| **Infrastructure** | EF Core + SQLite, OpenAI/Anthropic/Mock sağlayıcıları, `Channel` kuyruğu, arka plan işçisi. | Application |
| **API** | Controller'lar, SignalR hub, `Program.cs`, hata → ProblemDetails eşlemesi. | Application, Infrastructure |

Application katmanı dış dünyayı yalnızca **port arayüzleri** üzerinden görür: `IWorkflowRunRepository`, `IUnitOfWork`, `IWorkflowQueue`, `IWorkflowEventPublisher`, `ILlmProviderResolver`.

## 3. Veri modeli

```mermaid
erDiagram
    WorkflowRun ||--o{ AgentStep : owns
    WorkflowRun ||--o{ AgentMessage : logs
    AgentStep ||--o{ AgentMessage : "produces"
    AgentStep }o--o{ AgentStep : "DependsOn / ParentStepId"
    WorkflowRun {
        Guid Id
        string Goal
        WorkflowStatus Status
        LlmProviderKind Provider
        string Model
        ExecutionPolicy Policy
        TokenUsage TotalUsage
        Guid PendingApprovalStepId
        string FinalOutput
        long Version
    }
    AgentStep {
        Guid Id
        AgentStepKind Kind
        AgentRole Role
        AgentStepStatus Status
        int RevisionCount
        bool CircuitBreakerTripped
        string Output
        TokenUsage Usage
        long TotalLatencyMs
    }
    AgentMessage {
        Guid Id
        long Sequence
        MessageType Type
        AgentRole FromRole
        AgentRole ToRole
        string Content
        string PayloadJson
        TokenUsage Usage
    }
```

- **AgentStepKind**: `Planning` → `Task` (Researcher/Architect) → `Review` (Critic, her iterasyon ayrı düğüm) → `Synthesis`. Bu adımlar UI'daki React Flow düğümleridir; `DependsOn` ve `ParentStepId` kenarlardır.
- **AgentMessage** sıralı (`Sequence`, boşluksuz) bir telemetri günlüğüdür: düşünce, çıktı, devir (handoff), inceleme, insan geri bildirimi, uyarı, hata.
- **TokenUsage** değişmez bir değer nesnesidir (prompt/completion token + tahmini USD maliyet); adım ve iş akışı seviyesinde toplanır.

## 4. Durum makineleri

Genel amaçlı, değişmez ve thread-safe `StateMachineDefinition<TState, TTrigger, TContext>` fluent bir builder ile kurulur; korumalı geçişleri (guard) ve terminal durumları destekler. Durum entity üzerinde tutulur, tanım tüm entity'ler arasında paylaşılır.

### WorkflowRun

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Planning: StartPlanning
    Planning --> Running: PlanAccepted [plan ≥ 1 görev]
    Running --> AwaitingApproval: RequestApproval [bekleyen adım var]
    AwaitingApproval --> Running: ApprovalResolved
    Running --> Synthesizing: BeginSynthesis [tüm görevler tamam]
    Synthesizing --> Completed: Complete
    Pending --> Failed: Fail
    Planning --> Failed: Fail
    Running --> Failed: Fail
    AwaitingApproval --> Failed: Fail
    Synthesizing --> Failed: Fail
    Running --> Cancelled: Cancel
    AwaitingApproval --> Cancelled: Cancel / insan Abort
```

### AgentStep (UI düğüm durumları)

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Thinking: Start
    Idle --> Reviewing: BeginReview (Critic adımı)
    Thinking --> Reviewing: SubmitForReview
    Thinking --> Completed: Complete
    Reviewing --> Completed: Complete
    Reviewing --> Thinking: RequestRevision [RevisionCount < MaxRevisions]
    Reviewing --> AwaitingApproval: RequireHumanApproval
    AwaitingApproval --> Completed: HumanApprove
    AwaitingApproval --> Thinking: HumanRevise [HumanRevisionCount < Max]
    Completed --> [*]
    Failed --> [*]
    Skipped --> [*]
```

Her aktif durumdan `Fail → Failed` ve `Skip → Skipped` geçişleri vardır.

## 5. Orkestrasyon akışı ve devre kesici

```mermaid
sequenceDiagram
    participant E as WorkflowEngine
    participant O as Orchestrator
    participant S as Researcher/Architect
    participant C as Critic
    participant H as İnsan (UI)
    E->>O: PlanAsync(goal) → execution_plan
    loop Her görev (topolojik sıra)
        E->>S: ExecuteAsync(görev + bağımlılık çıktıları + geri bildirim)
        S-->>E: agent_work_output
        E->>C: ReviewAsync(çıktı)
        C-->>E: review_result (verdict, score, issues)
        alt onaylandı ve skor ≥ MinAcceptScore
            opt RequiresHumanApproval
                E->>H: approval.requested (iş akışı duraklar)
                H-->>E: Approve / Revise(+geri bildirim) / Abort
            end
        else revizyon bütçesi var
            E->>S: geri bildirimle tekrar
        else bütçe bitti → devre kesici açılır
            Note over E: AcceptLastOutput · EscalateToHuman · FailWorkflow
        end
    end
    E->>O: SynthesizeAsync(tüm çıktılar) → final_report
```

- **Devre kesici iki katmanda uygulanır:** durum makinesindeki guard (`RevisionCount < MaxRevisions`) ve `AgentStep.RequestRevision` içindeki `RevisionLimitExceededException`. Motor politikayı (`CircuitBreakerAction`) uygular; insan onayı gereken adımlarda bütçe bittiğinde karar insana taşınır.
- **İnsan revizyonları da sınırlıdır** (`MaxHumanRevisions`); onay zaman aşımı (`HumanApprovalTimeout`) iş akışını iptal eder.
- **İnsan onayı yarışsız çalışır:** motor `IHumanApprovalGate.Open` ile bileti, duraklama durumunu yayımlamadan *önce* açar; böylece hızlı bir kullanıcı kararı kaybolmaz. API kararı aggregate'e yazmaz, motora iletir (aggregate'in tek sahibi motordur).
- **İptal:** `IWorkflowExecutionRegistry` çalışan her iş akışı için bağlı bir `CancellationToken` tutar; API'den iptal, onay beklerken bile motoru durdurur.

## 6. Structured outputs (JSON şemaları)

| Şema | Üreten | C# tipi | Ek doğrulama |
|---|---|---|---|
| `execution_plan` | Orchestrator | `ExecutionPlanOutput` | benzersiz id, bağımlılıklar yalnızca önceki görevlere, görev sayısı ≤ `MaxPlanTasks` |
| `agent_work_output` | Researcher, Architect | `AgentWorkOutput` | içerik ≥ 40 karakter, `confidence` 0-1 |
| `review_result` | Critic | `ReviewOutput` | skor 0-10, revizyon isteği en az bir bulgu içerir, kritik bulgu varken onay yok |
| `final_report` | Orchestrator | `FinalReportOutput` | başlık, özet, en az bir bölüm |

Şemalar katı (`additionalProperties: false`, tüm alanlar `required`) yazılmıştır; OpenAI `json_schema` strict modu ve Anthropic `output_config.format` ile doğrudan kullanılabilir. `StructuredLlmInvoker`, şemaya uymayan yanıtta hataları modele geri besleyip sınırlı sayıda **onarım denemesi** yapar; token ve gecikme tüm denemeler boyunca toplanır.

## 7. Gerçek zamanlı olaylar (SignalR sözleşmesi)

Domain olayları aggregate üzerinde gerçekleştikleri sırayla toplanır, **kalıcılaştırıldıktan sonra** `DomainEventDispatcher` ile yayımlanır. Yayınlama best-effort'tur; bağlantısı kopan bir dashboard iş akışını bozmaz, REST'ten `afterSequence` ile yeniden senkronize olur.

| `type` | Ne zaman |
|---|---|
| `workflow.created`, `workflow.status_changed` | yaşam döngüsü |
| `step.created`, `step.status_changed` | kanvas düğümleri ve animasyonlar |
| `message.recorded` | canlı terminal (düşünce, çıktı, devir, inceleme) |
| `telemetry.token_usage` | her LLM çağrısı: token, maliyet, gecikme, iş akışı toplamı |
| `approval.requested`, `approval.resolved` | Human-in-the-Loop modalı |
| `circuit_breaker.tripped` | döngü koruması uyarısı |

## 8. Klasör yapısı

```text
agent-orchestrator/
├── AgentOrchestrator.sln
├── Directory.Build.props            # net8.0, nullable, analyzers, warnings-as-errors
├── global.json · .editorconfig · .gitignore
├── docs/
│   └── ARCHITECTURE.md
├── src/
│   ├── AgentOrchestrator.Domain/
│   │   ├── Common/                  # Entity, AggregateRoot, Guard
│   │   ├── Entities/                # WorkflowRun, AgentStep, AgentMessage
│   │   ├── Enums/                   # WorkflowStatus/Trigger, AgentStepStatus/Trigger, AgentRole, ...
│   │   ├── Events/                  # IDomainEvent + 9 domain olayı
│   │   ├── Exceptions/              # DomainException, InvalidStateTransition, RevisionLimitExceeded
│   │   ├── StateMachine/            # generic builder/definition + Workflow & AgentStep makineleri
│   │   └── ValueObjects/            # TokenUsage, ExecutionPolicy, PlannedTask
│   ├── AgentOrchestrator.Application/
│   │   ├── Abstractions/            # Llm, Persistence, Messaging portları
│   │   ├── Agents/                  # Orchestrator, Researcher, Architect, Critic, PromptLibrary, StructuredLlmInvoker
│   │   ├── Common/Exceptions/       # NotFound, Conflict, Validation, StructuredOutput, ...
│   │   ├── Configuration/           # OrchestratorOptions
│   │   ├── Orchestration/           # WorkflowEngine, HumanApprovalGate, WorkflowExecutionRegistry
│   │   ├── Pricing/                 # ModelPricingCatalog
│   │   ├── Realtime/                # WorkflowEvent sözleşmesi, mapper, dispatcher
│   │   ├── StructuredOutputs/       # 4 JSON şeması + parser
│   │   ├── Workflows/               # IWorkflowService, DTO'lar, istekler
│   │   └── DependencyInjection.cs
│   ├── AgentOrchestrator.Infrastructure/
│   │   ├── Persistence/             # AppDbContext, Configurations/, Converters/, WorkflowRunRepository,
│   │   │                            # DatabaseInitializer (migrate + kurtarma), Migrations/
│   │   ├── Llm/                     # HttpLlmProviderBase, OpenAiProvider, AnthropicProvider,
│   │   │   │                        # LlmProviderResolver, InMemoryLlmCredentialStore, LlmOptions
│   │   │   └── Mock/                # MockLlmProvider, MockScenario, MockContentGenerator, TokenEstimator
│   │   ├── Queue/                   # ChannelWorkflowQueue (bounded Channel)
│   │   ├── Workers/                 # WorkflowWorker (BackgroundService, N paralel slot)
│   │   └── DependencyInjection.cs
│   └── AgentOrchestrator.Api/
│       ├── Controllers/             # WorkflowsController, ProvidersController
│       ├── Hubs/                    # WorkflowHub, IWorkflowClient, SignalRWorkflowEventPublisher
│       ├── ErrorHandling/           # GlobalExceptionHandler (istisna → ProblemDetails)
│       ├── Contracts/ · Extensions/ # istek sözleşmeleri, JSON/CORS/Swagger kurulumu
│       └── Program.cs · appsettings.json · Dockerfile
├── tests/
│   ├── AgentOrchestrator.UnitTests/        # Domain, parser, motor, servis, sağlayıcı, SQLite retry testleri (75 test)
│   └── AgentOrchestrator.IntegrationTests/ # WebApplicationFactory + gerçek SQLite + SignalR + güvenlik + yarış koşulları (30 test)
├── web/                             # React 18 + TS + Vite + Tailwind + @xyflow/react
│   ├── package.json · vite.config.ts (dev proxy → :5080) · tailwind.config.js · eslint.config.js
│   ├── Dockerfile · nginx.conf      # node build → nginx; /api, /health, /hubs (WebSocket) proxy
│   └── src/
│       ├── api/                     # types.ts (backend sözleşmesi), client.ts (fetch + ProblemDetails)
│       ├── hooks/useWorkflowHub.ts  # SignalR: sonsuz yeniden bağlanma, grup yeniden katılımı, afterSequence senkronu
│       ├── state/workflowReducer.ts # snapshot + olay projeksiyonu (idempotent)
│       ├── lib/                     # rol paleti, biçimlendirme, Critic skor ayrıştırma, analitik hesapları
│       ├── components/canvas/       # WorkflowCanvas, AgentNode, FlowEdge, canvasModel (DAG yerleşimi)
│       ├── components/inspector/    # StepInspector (çıktı, Critic skoru, düşünceler, onay eylemleri)
│       ├── components/layout/       # TopControlBar, HistoryDrawer (geçmiş çalıştırmalar)
│       ├── components/approval/     # ApprovalModal, DecisionControls (Onayla / Revize iste / Durdur)
│       ├── components/panels/       # BottomDock, TerminalPanel, AnalyticsPanel (Recharts)
│       └── App.tsx
├── docker-compose.yml · .env.example · .dockerignore
└── README.md                        # İngilizce proje tanıtımı
```

## 9. Doğrulama

```bash
dotnet build -c Release   # 0 uyarı, 0 hata (TreatWarningsAsErrors açık)
dotnet test               # 75 birim + 30 entegrasyon testi geçiyor
```

Motor testleri gerçek DI grafiğini (`AddApplication`) bellek içi portlarla kurar ve şunları uçtan uca doğrular: mutlu yol, Critic revizyon döngüsü, devre kesicinin iki politikası, bozuk JSON onarımı, insan onayıyla revize + onay, insan iptali, onay beklerken iptal ve onay zaman aşımı.

Entegrasyon testleri gerçek API'yi (EF Core + SQLite dosyası, Channel kuyruğu, arka plan işçisi, SignalR) gecikmesiz Mock sağlayıcıyla ayağa kaldırır: onaylı uçtan uca akış, insan revizyonu, ProblemDetails hataları, CORS, çalışma zamanında API anahtarı, SQLite gidiş-dönüşü, `Version` eşzamanlılık belirteci, yeniden başlatmada yarım kalan koşuların kurtarılması, devre kesicinin uçtan uca tetiklenmesi ve SignalR olay akışı.

## 10. Yapılandırma ve çalıştırma

```bash
dotnet run --project src/AgentOrchestrator.Api      # http://localhost:5080, Swagger: /swagger
```

| Ayar | Ortam değişkeni | Varsayılan |
|---|---|---|
| SQLite bağlantısı | `ConnectionStrings__Orchestrator` | `Data Source=data/orchestrator.db` |
| Açılışta migrate / kurtarma | `Database__MigrateOnStartup`, `Database__RecoverOnStartup` | `true` |
| OpenAI anahtarı / adresi | `Llm__OpenAI__ApiKey`, `Llm__OpenAI__BaseUrl` | boş → Mock'a düşer |
| Anthropic anahtarı | `Llm__Anthropic__ApiKey` | boş → Mock'a düşer |
| Anthropic ret yedeklemesi | `Llm__Anthropic__EnableRefusalFallbacks` | `true` |
| Mock gecikme çarpanı | `Llm__Mock__LatencyMultiplier` | `1.0` |
| Mock Critic ret oranı | `Llm__Mock__CriticRejectionRate` | `0.35` |
| Eşzamanlı iş akışı | `Worker__MaxConcurrency` | `2` |
| Frontend kökenleri (CORS) | `Cors__AllowedOrigins__0` | `http://localhost:5173`, `http://127.0.0.1:5173` |

API anahtarları yalnızca bellekte tutulur: `PUT /api/providers/{OpenAI|Anthropic}/api-key` ile çalışma zamanında ayarlanır, `DELETE` ile silinir; hiçbir zaman veritabanına yazılmaz, loglanmaz veya yanıtlarda döndürülmez. Anahtarı olmayan bir sağlayıcı istenirse iş akışı Mock sağlayıcıya düşer.

| Uç nokta | Açıklama |
|---|---|
| `POST /api/workflows` | iş akışı oluşturur ve kuyruğa alır (201 + Location) |
| `GET /api/workflows?page&pageSize&status` | sayfalı liste |
| `GET /api/workflows/{id}` | adımlarla birlikte anlık görüntü |
| `GET /api/workflows/{id}/messages?afterSequence&limit` | terminal geçmişi / yeniden senkronizasyon |
| `GET /api/workflows/{id}/metrics` | rol ve adım bazında token, maliyet, gecikme |
| `POST /api/workflows/{id}/approvals` | Approve / Revise / Abort (202) |
| `POST /api/workflows/{id}/cancel` | iptal (202) |
| `GET /api/providers` | sağlayıcıların yapılandırma durumu |
| `GET /health` | veritabanı sağlık kontrolü |
| `/hubs/workflows` | SignalR: `SubscribeToWorkflow(id)`, `SubscribeToAll()`; istemci metodu `WorkflowEvent` |

## 11. Frontend

```bash
cd web && npm ci
npm run dev      # http://localhost:5173 (REST ve /hubs istekleri :5080'e proxy'lenir)
npm run build    # tsc -b + vite build
npm run lint     # ESLint strictTypeChecked + react-hooks
```

**Gerçek zamanlı senkronizasyon.** `useWorkflowHub` her (yeniden) bağlantıda `SubscribeToAll` ve `SubscribeToWorkflow(id)` çağırır (grup üyeliği bağlantıya özeldir), ardından REST'ten anlık görüntüyü ve `/messages?afterSequence=<son uygulanan>` ile kaçırılan mesajları çeker. Bu sırada gelen olaylar tamponlanır ve anlık görüntünün üzerine yeniden oynatılır. Yaşam döngüsü ve onay olayları hem iş akışı hem de "all" grubundan geldiği için içerik bazında tekilleştirilir. Reducer'daki tüm geçişler idempotenttir. Canlı `message.recorded` olayları da REST ile aynı `payloadJson` alanını taşır; Critic skoru inspector'da anında görünür.

**Kanvas.** Görevler bağımlılık derinliğine göre sütunlara yerleşir (Planlama → görevler → Sentez). Her görevin altında, iterasyon başına bir Critic inceleme düğümü bulunur; revizyon döngüsü yukarıdan aşağı okunur. Çalışan düğümler parlar; iş taşıyan kenarlar akan çizgi ve hareketli parçacıkla canlandırılır. Bir düğüme tıklamak sağdaki inspector'ı açar. Onay bekleyen adım için onay modalı açılır (Onayla / Revize iste / Durdur); aynı kontroller inspector içinde de vardır.

## 12. Analitik ve telemetri panelleri (Faz 4)

- **Alt dock (`BottomDock`)**: katlanabilir, sürüklenerek yeniden boyutlanır (180 px – ekranın %70'i); sekme, yükseklik ve katlanma durumu `localStorage`'da tutulur.
- **Terminal (`TerminalPanel`)**: mesajlar ve devre kesici tetiklemeleri zaman damgalı, rol (Orchestrator, Researcher, Architect, Critic, İnsan, Sistem) ve tip (thought, handoff, output, review, human, system, warning, error, breaker) filtreli tek bir akışta. Arama, "takip" (otomatik kaydırma) ve satır genişletme vardır; nişan ikonu adımı kanvasta seçer.
- **Analitik (`AnalyticsPanel`)**: token / maliyet / gecikme / revizyon / devre kesici kutucukları, rol bazında token ve maliyet çubukları (doğrudan etiketli), adım bazında gecikme grafiği (rol rengiyle, tıklanınca adımı seçer). Rol paleti dataviz doğrulayıcısından koyu yüzeyde (#10141c) geçen sırayla seçildi: Orchestrator #338ced, Researcher #e76624, Architect #00a888, Critic #d28e05.
- **Geçmiş (`HistoryDrawer`)**: sol üst menü ikonundan açılır; SQLite'taki koşuları duruma göre filtreler, hedefe göre arar, 25'lik sayfalarla yükler; seçilen koşunun kanvası ve raporu geri yüklenir.
- **Onay modalı (`ApprovalModal`)**: onay beklenen adımda otomatik açılır; çıktı, son Critic skoru ve metrikleri gösterir. Esc kararı erteler, üst bardaki yanıp sönen durum rozeti modalı yeniden açar.

## 13. Docker

```bash
cp .env.example .env
docker compose up --build        # UI: http://localhost:8080 · API: http://localhost:5080
```

- `src/AgentOrchestrator.Api/Dockerfile`: çok aşamalı (sdk → aspnet), restore katmanı önbelleklenir; non-root `app` kullanıcısı, SQLite `/app/data` volume'unda; HEALTHCHECK, imajda curl olmadığı için bash `/dev/tcp` ile `/health` yoklar.
- `web/Dockerfile`: `node:22-alpine` ile `npm ci && npm run build`, ardından `nginx:1.27-alpine`.
- `web/nginx.conf`: SPA + aynı kökenden `/api`, `/health` ve `/hubs` (WebSocket upgrade, 1 saatlik zaman aşımı, buffering kapalı) proxy'si. Upstream Docker DNS'i ile periyodik yeniden çözülür (`resolve`), bu yüzden api konteyneri yeniden oluşturulup IP'si değişse bile nginx'i yeniden başlatmak gerekmez. Yalnızca IPv4 dinlenir; IPv6'sı kapalı hostlarda da açılır.
- `docker-compose.yml`: web servisi api `service_healthy` olana kadar bekler; anahtarlar ve ayarlar `.env` üzerinden geçer.

Doğrulama: iki imaj derlendi, iki konteyner de healthy; tarayıcı E2E testi nginx üzerinden SignalR'ın WebSocket kullandığını, iki onaylı tam akışı, api konteyneri yeniden oluşturulduktan sonra otomatik yeniden bağlanmayı ve geçmişten geri yüklemeyi doğruladı (konsol hatası yok).

## 14. Güvenlik, dayanıklılık ve CI (Faz 5)

```mermaid
flowchart LR
    REQ[İstek] --> SCHEME{X-Api-Key var mı?}
    SCHEME -- evet --> AK[ApiKeyAuthenticationHandler<br/>SHA-256 + sabit zamanlı karşılaştırma]
    SCHEME -- hayır --> JWT[JwtBearer<br/>HS256 · issuer · audience · süre]
    AK --> AUTHZ[Yetkilendirme politikaları<br/>operator · admin · fallback: oturum zorunlu]
    JWT --> AUTHZ
    AUTHZ --> RL[Rate limiter<br/>kullanıcı / IP bölümlü]
    RL --> CTRL[Controller] --> SVC[WorkflowService<br/>ICurrentUser + CanBeSteeredBy]
```

**Kimlik doğrulama.**
- Tek bir policy scheme, `X-Api-Key` başlığı varsa API anahtarı işleyicisini, yoksa JWT bearer'ı seçer.
- Token claim'leri: `sub`, `name`, `role`, `auth_method`.
- SignalR için token `/hubs` altında `access_token` sorgu parametresiyle okunur; nginx erişim logları sorgu dizesini yazmaz.
- İmza anahtarı `Auth:Jwt:SigningKey` ile verilir; en az 32 bayt olduğu açılışta doğrulanır. Verilmezse 512 bitlik anahtar bir kez üretilir ve `data/jwt-signing.key` dosyasına 0600 izniyle yazılır.
- `POST /api/auth/demo-token` yalnızca `Auth:DemoTokens:Enabled=true` iken çalışır: Development'ta ve docker-compose demosunda açık, varsayılan olarak kapalıdır.

**Yetkilendirme.**
- `operator` politikası Operator veya Admin, `admin` politikası yalnızca Admin ister.
- Fallback politikası, özniteliği unutulmuş her uç noktada oturum ister: hata durumunda kapalı kalır.
- Sağlayıcı anahtarlarını yalnızca Admin değiştirebilir.
- İş akışı sahipliği domain kuralıdır: `WorkflowRun.CreatedBy` alanı (migration `AddWorkflowOwner`) ve `CanBeSteeredBy(userId, isAdmin)`.
- `WorkflowService`, `ICurrentUser` portu üzerinden onay, revize, abort ve iptalde sahipliği denetler; ihlal `ForbiddenException` → 403 döner. API katmanı bu portu `HttpContextCurrentUser` ile uygular; arka plan işçisi anonimdir.

**Hız sınırlama.**

| Politika | Uygulandığı yer | Varsayılan |
|---|---|---|
| `workflow-create` (kayan pencere) | `POST /api/workflows` | 10 / dk |
| `api` (sabit pencere) | diğer REST çağrıları | 300 / dk |
| `auth` (IP başına) | `/api/auth/config`, `/api/auth/demo-token` | 20 / dk |

- Bölümleme oturum açmış kullanıcıya göre yapılır, anonim çağrılarda IP'ye göre.
- Reddedilen istek 429 ProblemDetails ve `Retry-After` alır.
- Docker'da `ReverseProxy:TrustForwardedHeaders` tek bir proxy adımına güvenir; API portu yalnızca localhost'a açıktır.

**SQLite dayanıklılığı.**
- **Bağlantı ayarları.** `SqlitePragmaInterceptor` her bağlantıda `busy_timeout` (5 sn), `foreign_keys=ON` ve `synchronous=NORMAL` uygular. `DatabaseInitializer` veritabanını WAL moduna alır.
- **Yeniden deneme.** `SqliteRetryingExecutionStrategy`, beklemeyle çözülemeyen `SQLITE_BUSY` / `SQLITE_LOCKED` hatalarında işlemi üstel geri çekilme ve jitter ile yeniden oynatır. SaveChanges kendi transaction'ında çalıştığı için bu yeniden oynatma atomiktir.
- **İyimser eşzamanlılık.** Bu çatışmalar körlemesine yeniden denenmez; kayıp güncelleme olmaması için böyledir.
  - `AppDbContext`, `IUnitOfWork.SaveChangesAsync` içinde `DbUpdateConcurrencyException` hatasını `ConcurrencyConflictException` hatasına çevirir (409). Böylece Application katmanı EF Core'a bağımlı olmaz.
  - İşçiyle yarışan bir iptal, kaybettiğinde çalışan motorun token'ına devredilir.
  - Yarışı kaybeden motor, kalıcı (daha yeni) durumu korur.

**Yarış koşulu testleri** (`ConcurrencyTests`, `SecurityTests`):
- Aynı adıma eşzamanlı 8 onay isteğinden tam olarak biri 202, diğerleri 409 alır.
- Eşzamanlı onay ve iptal, 3 turda da tek ve tutarlı bir terminal duruma varır.
- Başka bir bağlantının kilitlediği veritabanında yazma başarısız olmaz, kilidin bırakılmasını bekler.
- 30 paralel yazıcının hiçbiri `SQLITE_BUSY` görmez.
- Yetkisiz anahtar değişikliği ve başkasının iş akışını yönetme 401/403 döner.

**CI** (`.github/workflows/ci.yml`, her push ve PR'da):
- **backend:** Release derlemesi (uyarılar hata) ve tüm testler.
- **frontend:** `npm ci`, lint ve build.
- **docker:** `docker compose build` ve `up --wait`, ardından nginx üzerinden duman testi: health, 401, demo girişi, Operator için 403 ve onaya kadar ilerleyen bir iş akışı.
