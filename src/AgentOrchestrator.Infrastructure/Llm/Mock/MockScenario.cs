using System.Globalization;

namespace AgentOrchestrator.Infrastructure.Llm.Mock;

/// <summary>Kinds of work the simulation recognises from a goal or task title.</summary>
internal enum MockTaskKind
{
    Requirements,
    DataModel,
    Security,
    Api,
    Architecture,
    Risk,
}

/// <summary>
/// What the simulation infers from the goal: language, business domain and which kinds of work
/// it mentions. Keeps every generated artefact consistent within one workflow.
/// </summary>
internal sealed class MockScenario
{
    private static readonly string[] TurkishMarkers = { " ve ", " için ", " bir ", "tasarla", "analiz", "et ", "oluştur", "dokümante" };

    private MockScenario(string goal, bool turkish, MockDomain domain, IReadOnlySet<MockTaskKind> kinds)
    {
        Goal = goal;
        Turkish = turkish;
        Domain = domain;
        Kinds = kinds;
    }

    public string Goal { get; }

    public bool Turkish { get; }

    public MockDomain Domain { get; }

    public IReadOnlySet<MockTaskKind> Kinds { get; }

    public static MockScenario From(string goal)
    {
        var text = $" {goal.ToLower(CultureInfo.GetCultureInfo("tr-TR"))} ";
        var turkish = goal.Any(c => "çğıöşüÇĞİÖŞÜ".Contains(c, StringComparison.Ordinal)) || TurkishMarkers.Any(m => text.Contains(m, StringComparison.Ordinal));

        var kinds = new HashSet<MockTaskKind> { MockTaskKind.Requirements };
        if (ContainsAny(text, "veritaban", "database", "şema", "schema", "veri model", "data model", "tablo", "table", "sql"))
        {
            kinds.Add(MockTaskKind.DataModel);
        }

        if (ContainsAny(text, "güvenlik", "security", "risk", "tehdit", "threat", "owasp", "zafiyet", "vulnerab"))
        {
            kinds.Add(MockTaskKind.Security);
        }

        if (ContainsAny(text, "api", "endpoint", "uç nokta", "dokümant", "document", "rest", "openapi"))
        {
            kinds.Add(MockTaskKind.Api);
        }

        if (kinds.Count == 1)
        {
            kinds.Add(MockTaskKind.Architecture);
            kinds.Add(MockTaskKind.Risk);
        }

        return new MockScenario(goal, turkish, MockDomain.Detect(text), kinds);
    }

    public string T(string turkish, string english) => Turkish ? turkish : english;

    public string Title(MockTaskKind kind) => kind switch
    {
        MockTaskKind.Requirements => T("Gereksinim ve kapsam analizi", "Requirements and scope analysis"),
        MockTaskKind.DataModel => T("Veritabanı şeması tasarımı", "Database schema design"),
        MockTaskKind.Security => T("Güvenlik risk analizi", "Security risk analysis"),
        MockTaskKind.Api => T("API uç noktaları ve dokümantasyon", "API endpoints and documentation"),
        MockTaskKind.Architecture => T("Çözüm mimarisi tasarımı", "Solution architecture design"),
        _ => T("Risk ve alternatif değerlendirmesi", "Risk and alternatives assessment"),
    };

    /// <summary>Maps a task title back to its kind (works for titles the simulation generated and for similar wording).</summary>
    public static MockTaskKind KindFromTitle(string? title)
    {
        var text = (title ?? string.Empty).ToLower(CultureInfo.GetCultureInfo("tr-TR"));
        if (ContainsAny(text, "şema", "schema", "veritaban", "database", "veri model", "data model"))
        {
            return MockTaskKind.DataModel;
        }

        if (ContainsAny(text, "güvenlik", "security", "tehdit", "threat"))
        {
            return MockTaskKind.Security;
        }

        if (ContainsAny(text, "api", "uç nokta", "endpoint", "dokümant", "document"))
        {
            return MockTaskKind.Api;
        }

        if (ContainsAny(text, "mimari", "architecture"))
        {
            return MockTaskKind.Architecture;
        }

        if (ContainsAny(text, "risk", "alternatif", "alternative"))
        {
            return MockTaskKind.Risk;
        }

        return MockTaskKind.Requirements;
    }

    private static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(n => text.Contains(n, StringComparison.Ordinal));
}

/// <summary>Business vocabulary used to make simulated designs concrete.</summary>
internal sealed record MockDomain(string NameTr, string NameEn, IReadOnlyList<MockEntity> Entities, IReadOnlyList<string> Services)
{
    public static MockDomain Detect(string text)
    {
        if (text.Contains("ticaret", StringComparison.Ordinal) || text.Contains("commerce", StringComparison.Ordinal) || text.Contains("shop", StringComparison.Ordinal) || text.Contains("sipariş", StringComparison.Ordinal))
        {
            return Commerce;
        }

        if (text.Contains("sağlık", StringComparison.Ordinal) || text.Contains("health", StringComparison.Ordinal) || text.Contains("hasta", StringComparison.Ordinal) || text.Contains("patient", StringComparison.Ordinal))
        {
            return Health;
        }

        return Generic;
    }

    public static readonly MockDomain Commerce = new(
        "e-ticaret",
        "e-commerce",
        new MockEntity[]
        {
            new("customers", "id UUID PK, email VARCHAR(320) UNIQUE NOT NULL, password_hash TEXT NOT NULL, full_name VARCHAR(200), created_at TIMESTAMPTZ NOT NULL", "email"),
            new("products", "id UUID PK, sku VARCHAR(64) UNIQUE NOT NULL, name VARCHAR(200) NOT NULL, price_cents BIGINT NOT NULL CHECK (price_cents >= 0), currency CHAR(3) NOT NULL, is_active BOOLEAN NOT NULL DEFAULT TRUE", "sku"),
            new("inventory", "product_id UUID PK FK→products, quantity INT NOT NULL CHECK (quantity >= 0), reserved INT NOT NULL DEFAULT 0, version INT NOT NULL", "product_id"),
            new("orders", "id UUID PK, customer_id UUID FK→customers, status VARCHAR(20) NOT NULL, total_cents BIGINT NOT NULL, currency CHAR(3) NOT NULL, placed_at TIMESTAMPTZ NOT NULL", "customer_id, placed_at DESC"),
            new("order_items", "order_id UUID FK→orders, product_id UUID FK→products, quantity INT NOT NULL CHECK (quantity > 0), unit_price_cents BIGINT NOT NULL, PRIMARY KEY (order_id, product_id)", "product_id"),
            new("payments", "id UUID PK, order_id UUID FK→orders UNIQUE, provider VARCHAR(40) NOT NULL, provider_ref VARCHAR(120) UNIQUE, status VARCHAR(20) NOT NULL, amount_cents BIGINT NOT NULL", "status"),
        },
        new[] { "catalog-service", "order-service", "payment-service", "inventory-service", "identity-service" });

    public static readonly MockDomain Health = new(
        "sağlık",
        "healthcare",
        new MockEntity[]
        {
            new("patients", "id UUID PK, national_id_hash CHAR(64) UNIQUE NOT NULL, full_name VARCHAR(200) NOT NULL, birth_date DATE NOT NULL", "national_id_hash"),
            new("practitioners", "id UUID PK, license_no VARCHAR(40) UNIQUE NOT NULL, specialty VARCHAR(80) NOT NULL", "specialty"),
            new("appointments", "id UUID PK, patient_id UUID FK→patients, practitioner_id UUID FK→practitioners, starts_at TIMESTAMPTZ NOT NULL, status VARCHAR(20) NOT NULL", "practitioner_id, starts_at"),
            new("encounters", "id UUID PK, appointment_id UUID FK→appointments UNIQUE, notes_encrypted BYTEA NOT NULL, created_at TIMESTAMPTZ NOT NULL", "appointment_id"),
            new("access_audit", "id BIGSERIAL PK, actor_id UUID NOT NULL, patient_id UUID NOT NULL, action VARCHAR(40) NOT NULL, at TIMESTAMPTZ NOT NULL", "patient_id, at DESC"),
        },
        new[] { "patient-service", "scheduling-service", "records-service", "audit-service" });

    public static readonly MockDomain Generic = new(
        "platform",
        "platform",
        new MockEntity[]
        {
            new("accounts", "id UUID PK, email VARCHAR(320) UNIQUE NOT NULL, display_name VARCHAR(120) NOT NULL, created_at TIMESTAMPTZ NOT NULL", "email"),
            new("workspaces", "id UUID PK, owner_id UUID FK→accounts, name VARCHAR(120) NOT NULL, plan VARCHAR(20) NOT NULL", "owner_id"),
            new("items", "id UUID PK, workspace_id UUID FK→workspaces, title VARCHAR(200) NOT NULL, status VARCHAR(20) NOT NULL, updated_at TIMESTAMPTZ NOT NULL", "workspace_id, status"),
            new("audit_log", "id BIGSERIAL PK, actor_id UUID NOT NULL, entity VARCHAR(40) NOT NULL, entity_id UUID NOT NULL, action VARCHAR(40) NOT NULL, at TIMESTAMPTZ NOT NULL", "entity, entity_id"),
        },
        new[] { "identity-service", "workspace-service", "item-service", "notification-service" });
}

internal sealed record MockEntity(string Table, string Columns, string IndexColumns);
