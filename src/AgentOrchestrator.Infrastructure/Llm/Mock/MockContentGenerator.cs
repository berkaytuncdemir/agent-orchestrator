using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentOrchestrator.Infrastructure.Llm.Mock;

/// <summary>
/// Produces schema-valid JSON for every structured output the agents request. Content is derived
/// from the goal (language, domain, kinds of work) so simulated runs read like real ones.
/// </summary>
internal static partial class MockContentGenerator
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    // ------------------------------------------------------------------ execution_plan

    public static string Plan(MockScenario s, int maxTasks)
    {
        var tasks = new List<object>();
        var keys = new Dictionary<MockTaskKind, string>();

        void Add(MockTaskKind kind, string role, string instruction, bool approval, params MockTaskKind[] dependsOn)
        {
            if (tasks.Count >= maxTasks)
            {
                return;
            }

            var key = $"t{tasks.Count + 1}";
            keys[kind] = key;
            tasks.Add(new
            {
                id = key,
                role,
                title = s.Title(kind),
                instruction,
                dependsOn = dependsOn.Where(keys.ContainsKey).Select(d => keys[d]).ToArray(),
                requiresHumanApproval = approval,
            });
        }

        var domain = s.T(s.Domain.NameTr, s.Domain.NameEn);
        Add(MockTaskKind.Requirements, "researcher",
            s.T($"{domain} hedefi için işlevsel ve işlevsel olmayan gereksinimleri, varsayımları ve kapsam dışı konuları çıkar; ölçek hedeflerini sayısal ver.",
                $"Extract functional and non-functional requirements, assumptions and out-of-scope items for the {domain} goal; give numeric scale targets."),
            false);

        if (s.Kinds.Contains(MockTaskKind.DataModel))
        {
            Add(MockTaskKind.DataModel, "architect",
                s.T("Gereksinimlere göre ilişkisel veri modelini tasarla: tablolar, kolon tipleri, anahtarlar, indeksler ve servis sahipliği. DDL örneği ver.",
                    "Design the relational data model from the requirements: tables, column types, keys, indexes and service ownership. Provide DDL."),
                true, MockTaskKind.Requirements);
        }

        if (s.Kinds.Contains(MockTaskKind.Architecture))
        {
            Add(MockTaskKind.Architecture, "architect",
                s.T("Servis sınırlarını, iletişim desenlerini ve veri akışını tanımlayan çözüm mimarisini tasarla.",
                    "Design the solution architecture: service boundaries, communication patterns and data flow."),
                true, MockTaskKind.Requirements);
        }

        if (s.Kinds.Contains(MockTaskKind.Security))
        {
            Add(MockTaskKind.Security, "researcher",
                s.T("Tasarımı STRIDE ve OWASP API Top 10'a göre analiz et; olasılık/etki/önlem içeren bir risk kaydı üret.",
                    "Analyse the design against STRIDE and the OWASP API Top 10; produce a risk register with likelihood, impact and mitigation."),
                false, MockTaskKind.DataModel, MockTaskKind.Architecture, MockTaskKind.Requirements);
        }

        if (s.Kinds.Contains(MockTaskKind.Api))
        {
            Add(MockTaskKind.Api, "architect",
                s.T("REST uç noktalarını (metot, yol, istek/yanıt, durum kodları, yetkilendirme) tasarla ve OpenAPI tarzında dokümante et; güvenlik önlemlerini uygula.",
                    "Design REST endpoints (method, path, request/response, status codes, auth) and document them OpenAPI-style, applying the security mitigations."),
                false, MockTaskKind.DataModel, MockTaskKind.Security, MockTaskKind.Architecture);
        }

        if (s.Kinds.Contains(MockTaskKind.Risk))
        {
            Add(MockTaskKind.Risk, "researcher",
                s.T("Mimari için riskleri ve alternatif yaklaşımları karşılaştır; öneriyi gerekçelendir.",
                    "Compare risks and alternative approaches for the architecture; justify the recommendation."),
                false, MockTaskKind.Architecture);
        }

        return Serialize(new
        {
            reasoning = new[]
            {
                s.T("Hedef analiz, tasarım ve dokümantasyon bileşenleri içeriyor; önce gereksinimler netleşmeli.", "The goal mixes analysis, design and documentation; requirements must come first."),
                s.T("Veri modeli geri dönüşü pahalı bir karar olduğu için insan onayına bağlandı.", "The data model is expensive to reverse, so it is gated on human approval."),
                s.T("Güvenlik analizi tasarımın üzerine kurulmalı, API dokümantasyonu ise her ikisini de kullanmalı.", "Security analysis builds on the design and the API documentation uses both."),
            },
            summary = s.T(
                $"Hedef {tasks.Count} göreve bölündü: önce gereksinimler, ardından tasarım, güvenlik ve dokümantasyon. Kritik tasarım kararı insan onayına sunulacak.",
                $"The goal was split into {tasks.Count} tasks: requirements first, then design, security and documentation. The critical design decision goes to human approval."),
            tasks,
        });
    }

    // ------------------------------------------------------------------ agent_work_output

    public static string Work(MockScenario s, string? taskTitle, int iteration, string? feedback)
    {
        var kind = MockScenario.KindFromTitle(taskTitle);
        var (content, decisions, thoughts) = kind switch
        {
            MockTaskKind.DataModel => DataModel(s),
            MockTaskKind.Security => Security(s),
            MockTaskKind.Api => Api(s),
            MockTaskKind.Architecture => Architecture(s),
            MockTaskKind.Risk => Risks(s),
            _ => Requirements(s),
        };

        if (iteration > 1)
        {
            var notes = new StringBuilder();
            notes.AppendLine(CultureInfo.InvariantCulture, $"> {s.T($"Revizyon {iteration}: geri bildirim doğrultusunda güncellendi.", $"Revision {iteration}: updated according to the feedback.")}").AppendLine();
            notes.Append(content);
            notes.AppendLine().AppendLine().AppendLine(CultureInfo.InvariantCulture, $"### {s.T("Revizyon Notları", "Revision Notes")}");
            foreach (var point in FeedbackPoints(feedback))
            {
                notes.AppendLine(CultureInfo.InvariantCulture, $"- {s.T("Ele alındı", "Addressed")}: {point}");
            }

            content = notes.ToString();
            thoughts = thoughts.Prepend(s.T("Önceki sürümdeki bulguları tek tek ele alıyorum.", "Addressing each finding from the previous version.")).ToArray();
        }

        return Serialize(new
        {
            thoughts,
            summary = s.T($"{taskTitle} tamamlandı; {decisions.Length} temel karar kayda geçti.", $"{taskTitle} completed; {decisions.Length} key decisions recorded."),
            content,
            keyDecisions = decisions,
            openQuestions = new[]
            {
                s.T("Beklenen tepe trafik (RPS) iş birimiyle doğrulanmalı.", "Peak traffic (RPS) must be confirmed with the business."),
            },
            confidence = Math.Round(0.72 + Math.Min(iteration - 1, 3) * 0.06, 2),
        });
    }

    private static (string Content, string[] Decisions, string[] Thoughts) Requirements(MockScenario s)
    {
        var content = new StringBuilder();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Kapsam", "Scope")}").AppendLine(s.T(
            $"Hedef: {Clip(s.Goal, 200)}",
            $"Goal: {Clip(s.Goal, 200)}")).AppendLine();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("İşlevsel gereksinimler", "Functional requirements")}");
        content.AppendLine(s.T("| # | Gereksinim | Öncelik |\n|---|---|---|", "| # | Requirement | Priority |\n|---|---|---|"));
        var index = 1;
        foreach (var entity in s.Domain.Entities.Take(5))
        {
            content.AppendLine(CultureInfo.InvariantCulture, $"| FR-{index++} | {s.T($"`{entity.Table}` kayıtlarının oluşturulması, sorgulanması ve güncellenmesi", $"Create, query and update `{entity.Table}` records")} | {(index <= 3 ? "P0" : "P1")} |");
        }

        content.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"## {s.T("İşlevsel olmayan gereksinimler", "Non-functional requirements")}");
        content.AppendLine(s.T(
            "- Kullanılabilirlik: %99,9 (aylık)\n- Gecikme: okuma p95 < 150 ms, yazma p95 < 300 ms\n- Ölçek: 2.000 RPS tepe, yıllık %40 büyüme\n- Uyumluluk: KVKK/GDPR, kişisel veriler şifreli\n- Gözlemlenebilirlik: dağıtık izleme ve yapılandırılmış loglar",
            "- Availability: 99.9% (monthly)\n- Latency: reads p95 < 150 ms, writes p95 < 300 ms\n- Scale: 2,000 RPS peak, 40% yearly growth\n- Compliance: GDPR, personal data encrypted\n- Observability: distributed tracing and structured logs"));
        content.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Varsayımlar ve kapsam dışı", "Assumptions and out of scope")}");
        content.AppendLine(s.T("- Tek bölge, çoklu erişilebilirlik alanı\n- Ödeme kartı verisi saklanmaz (PCI kapsamı sağlayıcıda)\n- Mobil istemci bu fazın dışında",
            "- Single region, multiple availability zones\n- Card data is never stored (PCI scope stays with the provider)\n- Mobile client is out of scope for this phase"));

        return (content.ToString(),
            new[] { s.T("Okuma ağırlıklı yük için önbellek katmanı öngörüldü", "A cache layer is planned for the read-heavy load"), s.T("Kişisel veriler alan bazında şifrelenecek", "Personal data is encrypted per field") },
            new[] { s.T("Hedefteki varlıkları ve aktörleri çıkarıyorum.", "Extracting the entities and actors in the goal."), s.T("Ölçek hedeflerini sayısallaştırıyorum ki tasarım doğrulanabilsin.", "Quantifying scale targets so the design can be validated.") });
    }

    private static (string, string[], string[]) DataModel(MockScenario s)
    {
        var content = new StringBuilder();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Varlıklar ve sahiplik", "Entities and ownership")}");
        content.AppendLine(s.T("| Tablo | Kolonlar | Sahip servis |\n|---|---|---|", "| Table | Columns | Owning service |\n|---|---|---|"));
        for (var i = 0; i < s.Domain.Entities.Count; i++)
        {
            var entity = s.Domain.Entities[i];
            content.AppendLine(CultureInfo.InvariantCulture, $"| `{entity.Table}` | {entity.Columns} | {s.Domain.Services[i % s.Domain.Services.Count]} |");
        }

        content.AppendLine().AppendLine("## DDL").AppendLine("```sql");
        foreach (var entity in s.Domain.Entities.Take(3))
        {
            content.AppendLine(CultureInfo.InvariantCulture, $"CREATE TABLE {entity.Table} (");
            var columns = entity.Columns.Split(", ").Where(c => !c.StartsWith("PRIMARY KEY", StringComparison.Ordinal)).ToList();
            content.AppendLine(string.Join(",\n", columns.Select(c => "    " + c.Replace(" PK", " PRIMARY KEY", StringComparison.Ordinal).Replace("FK→", "REFERENCES ", StringComparison.Ordinal))));
            content.AppendLine(");");
            content.AppendLine(CultureInfo.InvariantCulture, $"CREATE INDEX ix_{entity.Table}_{entity.IndexColumns.Split(',')[0].Trim().Replace(" DESC", string.Empty, StringComparison.Ordinal)} ON {entity.Table} ({entity.IndexColumns});").AppendLine();
        }

        content.AppendLine("```").AppendLine();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Tasarım notları", "Design notes")}");
        content.AppendLine(s.T(
            "- Her servis kendi şemasının sahibidir (database-per-service); servisler arası referanslar yalnızca kimlik ile tutulur.\n- Para birimleri tam sayı (cent) olarak saklanır; kayan nokta kullanılmaz.\n- Eşzamanlılık için `version` kolonu ile iyimser kilitleme uygulanır.\n- Servisler arası tutarlılık outbox deseni ve olaylar ile sağlanır.",
            "- Each service owns its schema (database-per-service); cross-service references are ids only.\n- Money is stored as integer cents, never floating point.\n- Optimistic locking via a `version` column handles concurrency.\n- Cross-service consistency uses the outbox pattern and events."));

        return (content.ToString(),
            new[] { "PostgreSQL 16", s.T("Servis başına veritabanı", "Database per service"), s.T("Outbox ile olay yayınlama", "Event publishing through an outbox") },
            new[] { s.T("Gereksinimlerdeki varlıkları tablolara eşliyorum.", "Mapping the entities from the requirements to tables."), s.T("Sorgu desenlerine göre indeksleri seçiyorum.", "Choosing indexes from the query patterns."), s.T("Servis sınırlarını veri sahipliğine göre çiziyorum.", "Drawing service boundaries by data ownership.") });
    }

    private static (string, string[], string[]) Security(MockScenario s)
    {
        var content = new StringBuilder();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Risk kaydı", "Risk register")}");
        content.AppendLine(s.T("| ID | Tehdit (STRIDE / OWASP) | Olasılık | Etki | Önlem |\n|---|---|---|---|---|", "| ID | Threat (STRIDE / OWASP) | Likelihood | Impact | Mitigation |\n|---|---|---|---|---|"));
        content.AppendLine(s.T(
            "| R1 | Nesne seviyesinde yetki ihlali (API1:2023 BOLA) | Yüksek | Yüksek | Her sorguda sahiplik kontrolü, UUID kimlikler |\n" +
            "| R2 | Kimlik doğrulama zafiyeti (API2) | Orta | Yüksek | OAuth 2.1 + PKCE, kısa ömürlü JWT, refresh token rotasyonu |\n" +
            "| R3 | Hız sınırı yokluğu (API4) | Yüksek | Orta | IP + kullanıcı bazlı token bucket, 429 + Retry-After |\n" +
            "| R4 | SQL enjeksiyonu (Tampering) | Düşük | Yüksek | Parametreli sorgular, ORM, en az yetkili DB kullanıcısı |\n" +
            "| R5 | Kişisel veri sızıntısı (Information Disclosure) | Orta | Yüksek | Alan bazında şifreleme, log maskeleme, KMS anahtar rotasyonu |\n" +
            "| R6 | Ödeme webhook sahteciliği (Spoofing) | Orta | Yüksek | HMAC imza doğrulama, idempotency anahtarı |",
            "| R1 | Broken object level authorization (API1:2023 BOLA) | High | High | Ownership check on every query, UUID identifiers |\n" +
            "| R2 | Broken authentication (API2) | Medium | High | OAuth 2.1 + PKCE, short-lived JWT, refresh token rotation |\n" +
            "| R3 | Missing rate limiting (API4) | High | Medium | Token bucket per IP and user, 429 + Retry-After |\n" +
            "| R4 | SQL injection (Tampering) | Low | High | Parameterised queries, ORM, least-privilege DB user |\n" +
            "| R5 | Personal data leakage (Information Disclosure) | Medium | High | Field-level encryption, log masking, KMS key rotation |\n" +
            "| R6 | Payment webhook spoofing (Spoofing) | Medium | High | HMAC signature verification, idempotency keys |"));
        content.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Öncelikli aksiyonlar", "Priority actions")}");
        content.AppendLine(s.T("1. R1 ve R2 yayına çıkmadan kapatılmalı.\n2. R5 için veri sınıflandırması yapılıp şifreleme anahtarları KMS'e taşınmalı.\n3. Güvenlik testleri (DAST) CI hattına eklenmeli.",
            "1. Close R1 and R2 before go-live.\n2. Classify data for R5 and move encryption keys to a KMS.\n3. Add security testing (DAST) to the CI pipeline."));

        return (content.ToString(),
            new[] { s.T("Varsayılan olarak her şey reddedilir (deny-by-default)", "Deny-by-default authorization"), s.T("Tüm dış çağrılarda idempotency anahtarı zorunlu", "Idempotency keys required on external calls") },
            new[] { s.T("Tasarımdaki güven sınırlarını işaretliyorum.", "Marking the trust boundaries in the design."), s.T("Her bileşen için STRIDE kategorilerini geziyorum.", "Walking STRIDE categories per component."), s.T("Riskleri olasılık ve etkiye göre sıralıyorum.", "Ranking risks by likelihood and impact.") });
    }

    private static (string, string[], string[]) Api(MockScenario s)
    {
        var resource = s.Domain.Entities.Count > 3 ? s.Domain.Entities[3].Table : s.Domain.Entities[0].Table;
        var main = s.Domain.Entities[1].Table;
        var content = new StringBuilder();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Uç noktalar", "Endpoints")}");
        content.AppendLine(s.T("| Metot | Yol | Açıklama | Yetki | Yanıtlar |\n|---|---|---|---|---|", "| Method | Path | Description | Auth | Responses |\n|---|---|---|---|---|"));
        content.AppendLine(CultureInfo.InvariantCulture, $"| GET | /api/v1/{main} | {s.T("Sayfalı liste (cursor)", "Cursor-paginated list")} | {s.T("Herkese açık", "Public")} | 200 |");
        content.AppendLine(CultureInfo.InvariantCulture, $"| GET | /api/v1/{main}/{{id}} | {s.T("Tekil kayıt", "Single record")} | {s.T("Herkese açık", "Public")} | 200, 404 |");
        content.AppendLine(CultureInfo.InvariantCulture, $"| POST | /api/v1/{resource} | {s.T("Oluştur (Idempotency-Key başlığı zorunlu)", "Create (Idempotency-Key header required)")} | Bearer | 201, 400, 401, 409, 422 |");
        content.AppendLine(CultureInfo.InvariantCulture, $"| GET | /api/v1/{resource}/{{id}} | {s.T("Sahiplik kontrollü okuma", "Ownership-checked read")} | Bearer | 200, 401, 403, 404 |");
        content.AppendLine(CultureInfo.InvariantCulture, $"| POST | /api/v1/{resource}/{{id}}/cancel | {s.T("Durum geçişi", "State transition")} | Bearer | 202, 409 |");
        content.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Örnek istek/yanıt", "Example request/response")}").AppendLine("```http");
        content.AppendLine(CultureInfo.InvariantCulture, $"POST /api/v1/{resource}\nAuthorization: Bearer <token>\nIdempotency-Key: 6f1c2d3e-...\nContent-Type: application/json\n");
        content.AppendLine("{ \"items\": [{ \"productId\": \"3f2a...\", \"quantity\": 2 }], \"currency\": \"TRY\" }").AppendLine();
        content.AppendLine("HTTP/1.1 201 Created\nLocation: /api/v1/" + resource + "/9b1e...\n");
        content.AppendLine("{ \"id\": \"9b1e...\", \"status\": \"pending\", \"totalCents\": 259800, \"currency\": \"TRY\" }").AppendLine("```").AppendLine();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Kurallar", "Conventions")}");
        content.AppendLine(s.T(
            "- Hatalar RFC 9457 `application/problem+json` formatında döner.\n- Sürümleme URL üzerinden (`/v1`); kırıcı değişiklik yeni sürüm gerektirir.\n- Hız sınırı başlıkları: `RateLimit-Limit`, `RateLimit-Remaining`, `Retry-After`.\n- Tüm uç noktalar OpenAPI 3.1 ile belgelenir ve sözleşme testleri CI'da çalışır.",
            "- Errors use RFC 9457 `application/problem+json`.\n- Versioning through the URL (`/v1`); breaking changes need a new version.\n- Rate limit headers: `RateLimit-Limit`, `RateLimit-Remaining`, `Retry-After`.\n- Every endpoint is documented with OpenAPI 3.1 and contract tests run in CI."));

        return (content.ToString(),
            new[] { s.T("Cursor tabanlı sayfalama", "Cursor-based pagination"), "RFC 9457 Problem Details", s.T("Yazma işlemlerinde Idempotency-Key", "Idempotency-Key on writes") },
            new[] { s.T("Veri modelindeki kaynakları REST kaynaklarına çeviriyorum.", "Turning data-model resources into REST resources."), s.T("Güvenlik risk kaydındaki önlemleri uç noktalara uyguluyorum.", "Applying the risk register mitigations to the endpoints.") });
    }

    private static (string, string[], string[]) Architecture(MockScenario s)
    {
        var content = new StringBuilder();
        content.AppendLine(CultureInfo.InvariantCulture, $"## {s.T("Bileşenler", "Components")}");
        content.AppendLine(s.T("| Servis | Sorumluluk | İletişim |\n|---|---|---|", "| Service | Responsibility | Communication |\n|---|---|---|"));
        foreach (var service in s.Domain.Services)
        {
            content.AppendLine(CultureInfo.InvariantCulture, $"| {service} | {s.T("Kendi verisinin sahibi, bağımsız dağıtılır", "Owns its data, deployed independently")} | {s.T("REST (senkron) + olaylar (asenkron)", "REST (sync) + events (async)")} |");
        }

        content.AppendLine().AppendLine("```mermaid").AppendLine("flowchart LR");
        content.AppendLine("  client[Client] --> gw[API Gateway]");
        foreach (var service in s.Domain.Services)
        {
            content.AppendLine(CultureInfo.InvariantCulture, $"  gw --> {service.Replace("-", "_", StringComparison.Ordinal)}[{service}]");
        }

        content.AppendLine("  bus[(Event bus)]").AppendLine("```");
        return (content.ToString(),
            new[] { s.T("API Gateway arkasında mikroservisler", "Microservices behind an API gateway"), s.T("Asenkron entegrasyon için olay veriyolu", "Event bus for asynchronous integration") },
            new[] { s.T("Bağlamları veri sahipliğine göre ayırıyorum.", "Splitting bounded contexts by data ownership."), s.T("Senkron çağrı zincirlerini kısa tutuyorum.", "Keeping synchronous call chains short.") });
    }

    private static (string, string[], string[]) Risks(MockScenario s)
    {
        var content = s.T(
            "## Alternatifler\n| Seçenek | Artı | Eksi |\n|---|---|---|\n| Modüler monolit | Basit dağıtım, düşük maliyet | Bağımsız ölçeklenemez |\n| Mikroservisler | Bağımsız ölçek ve ekip özerkliği | Operasyonel karmaşıklık |\n\n## Öneri\nİlk sürüm modüler monolit olarak başlamalı, sınırlar mikroservis ayrımına hazır tutulmalı.",
            "## Alternatives\n| Option | Pros | Cons |\n|---|---|---|\n| Modular monolith | Simple deployment, low cost | Cannot scale parts independently |\n| Microservices | Independent scaling and team autonomy | Operational complexity |\n\n## Recommendation\nStart as a modular monolith with boundaries ready to split into services.");
        return (content,
            new[] { s.T("Modüler monolit ile başla", "Start with a modular monolith") },
            new[] { s.T("Alternatifleri maliyet ve risk açısından karşılaştırıyorum.", "Comparing alternatives on cost and risk.") });
    }

    // ------------------------------------------------------------------ review_result

    public static string Review(MockScenario s, string? taskTitle, bool approve, int iteration)
    {
        var kind = MockScenario.KindFromTitle(taskTitle);
        if (approve)
        {
            var minorIssue = new
            {
                severity = "low",
                description = s.T("Birkaç örnek daha eklenebilir.", "A few more examples would help."),
                suggestion = s.T("Uç durumlar için örnek ekleyin.", "Add examples for edge cases."),
            };

            return Serialize(new
            {
                reasoning = new[]
                {
                    s.T("Çıktı talimattaki tüm maddeleri karşılıyor.", "The output covers every point of the instruction."),
                    s.T("Kararlar gerekçelendirilmiş ve uygulanabilir.", "Decisions are justified and implementable."),
                },
                verdict = "approved",
                score = Math.Min(10, 7 + iteration),
                issues = new[] { minorIssue }.Take(iteration == 1 ? 1 : 0).ToArray(),
                feedback = s.T("Üzerine inşa edilebilecek kalitede. Onaylandı.", "Good enough to build on. Approved."),
            });
        }

        var issue = kind switch
        {
            MockTaskKind.DataModel => (s.T("`inventory` tablosunda eşzamanlı rezervasyon için kilitleme stratejisi tanımsız.", "No locking strategy for concurrent reservations in `inventory`."),
                                       s.T("İyimser kilitleme (version kolonu) veya SELECT ... FOR UPDATE stratejisini belirtin.", "Specify optimistic locking (version column) or SELECT ... FOR UPDATE.")),
            MockTaskKind.Security => (s.T("Risk kaydında oturum yönetimi ve token iptali ele alınmamış.", "The risk register does not cover session management and token revocation."),
                                      s.T("Token iptal listesi ve kısa ömürlü erişim tokenı stratejisini ekleyin.", "Add a token revocation list and short-lived access token strategy.")),
            MockTaskKind.Api => (s.T("Hata yanıtlarının şeması ve sayfalama parametreleri belgelenmemiş.", "Error response schema and pagination parameters are undocumented."),
                                 s.T("`limit`/`cursor` parametrelerini ve problem+json örneğini ekleyin.", "Document `limit`/`cursor` and add a problem+json example.")),
            _ => (s.T("Ölçek hedefleri ölçülebilir kabul kriterlerine bağlanmamış.", "Scale targets are not tied to measurable acceptance criteria."),
                  s.T("Her işlevsel olmayan gereksinim için doğrulama yöntemi yazın.", "Write a verification method for each non-functional requirement.")),
        };

        return Serialize(new
        {
            reasoning = new[]
            {
                s.T("Talimatla karşılaştırınca bir eksik dikkat çekiyor.", "Compared with the instruction, one gap stands out."),
                s.T("Bu eksik sonraki görevleri doğrudan etkiler.", "This gap directly affects downstream tasks."),
            },
            verdict = "revision_requested",
            score = 5,
            issues = new[] { new { severity = "high", description = issue.Item1, suggestion = issue.Item2 } },
            feedback = s.T($"Revizyon gerekli: {issue.Item1}", $"Revision needed: {issue.Item1}"),
        });
    }

    // ------------------------------------------------------------------ final_report

    public static string Report(MockScenario s, string synthesisPrompt)
    {
        var sections = TaskHeading().Matches(synthesisPrompt)
            .Select((match, index) =>
            {
                var start = match.Index + match.Length;
                var next = TaskHeading().Match(synthesisPrompt, start);
                var end = next.Success ? next.Index : synthesisPrompt.LastIndexOf("Write the final report", StringComparison.Ordinal);
                if (end < start)
                {
                    end = synthesisPrompt.Length;
                }

                var body = synthesisPrompt[start..end].Trim();
                return new { heading = match.Groups["title"].Value.Trim(), content = Clip(body, 2_500) };
            })
            .Where(x => x.content.Length > 0)
            .ToList();

        if (sections.Count == 0)
        {
            sections.Add(new { heading = s.T("Sonuç", "Result"), content = s.T("Görev çıktıları birleştirildi.", "Task outputs were merged.") });
        }

        return Serialize(new
        {
            title = s.T($"Nihai Rapor: {Clip(s.Goal, 70)}", $"Final Report: {Clip(s.Goal, 70)}"),
            executiveSummary = s.T(
                $"{sections.Count} uzman görevinin onaylı çıktıları birleştirildi. Tasarım {s.Domain.NameTr} alanının gereksinimlerine göre şekillendi, güvenlik riskleri önlemleriyle eşlendi ve uygulanabilir bir yol haritası çıkarıldı.",
                $"Approved outputs of {sections.Count} specialist tasks were merged. The design follows the {s.Domain.NameEn} requirements, security risks are paired with mitigations and an actionable roadmap is included."),
            sections,
            risks = new[]
            {
                s.T("Tepe trafik varsayımları doğrulanmadan kapasite planı kesinleşmemeli.", "Capacity planning should not be final before peak traffic assumptions are validated."),
                s.T("Servisler arası tutarlılık olay teslim garantilerine bağlı.", "Cross-service consistency depends on event delivery guarantees."),
            },
            nextSteps = new[]
            {
                s.T("Veri modelini migration olarak kodla ve sözleşme testlerini yaz.", "Implement the data model as migrations and write contract tests."),
                s.T("Yüksek öncelikli güvenlik önlemlerini ilk sprintte uygula.", "Implement the high-priority security mitigations in the first sprint."),
                s.T("Yük testi ile p95 hedeflerini doğrula.", "Validate the p95 targets with a load test."),
            },
        });
    }

    // ------------------------------------------------------------------ helpers

    private static IEnumerable<string> FeedbackPoints(string? feedback)
    {
        if (string.IsNullOrWhiteSpace(feedback))
        {
            return new[] { "-" };
        }

        var lines = feedback.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var issues = lines.Where(l => l.StartsWith("- [", StringComparison.Ordinal)).Select(l => Clip(l[2..], 200)).Take(3).ToList();
        return issues.Count > 0 ? issues : new[] { Clip(lines[0], 200) };
    }

    private static string Clip(string text, int max) =>
        text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1).TrimEnd(), "…");

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);

    [GeneratedRegex(@"^### (?<title>.+) \((Researcher|Architect)\)\s*$", RegexOptions.Multiline)]
    private static partial Regex TaskHeading();
}
