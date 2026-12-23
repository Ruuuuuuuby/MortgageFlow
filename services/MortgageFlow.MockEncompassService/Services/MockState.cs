using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using MortgageFlow.MockEncompassService.Contracts;

namespace MortgageFlow.MockEncompassService.Services;

public sealed class MockAuthOptions
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public int TokenLifetimeSeconds { get; set; } = 300;
}

public sealed class MockTokenRegistry
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokens = new(StringComparer.Ordinal);
    public TokenResponse Issue(int expiresIn)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(36)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        _tokens[raw] = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
        return new TokenResponse(raw, "Bearer", expiresIn);
    }
    public bool IsValid(string token) => _tokens.TryGetValue(token, out var expiry) && expiry > DateTimeOffset.UtcNow;
    public bool Authenticate(string clientId, string secret, MockAuthOptions options)
    {
        static bool FixedEquals(string left, string right) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
        return FixedEquals(clientId, options.ClientId) && FixedEquals(secret, options.ClientSecret);
    }
}

public sealed class MockExternalState : IDisposable
{
    private readonly object _gate = new();
    private readonly SqliteConnection _connection;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public MockExternalState(IConfiguration configuration)
    {
        var path = configuration["MockState:DatabasePath"] ?? "/data/mock-encompass.db";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Shared, DefaultTimeout = 10 }.ToString());
        _connection.Open();
        using var command = _connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000; CREATE TABLE IF NOT EXISTS ExternalLoans (Id TEXT PRIMARY KEY, Payload TEXT NOT NULL); CREATE TABLE IF NOT EXISTS Borrowers (LoanId TEXT PRIMARY KEY REFERENCES ExternalLoans(Id) ON DELETE CASCADE, Payload TEXT NOT NULL); CREATE TABLE IF NOT EXISTS Documents (Id TEXT PRIMARY KEY, LoanId TEXT NOT NULL REFERENCES ExternalLoans(Id) ON DELETE CASCADE, Payload TEXT NOT NULL); CREATE TABLE IF NOT EXISTS CreationKeys (Key TEXT PRIMARY KEY, LoanId TEXT NOT NULL UNIQUE REFERENCES ExternalLoans(Id) ON DELETE CASCADE);";
        command.ExecuteNonQuery();
    }

    public bool IsReady { get { lock (_gate) { using var cmd = _connection.CreateCommand(); cmd.CommandText = "SELECT 1"; return Convert.ToInt32(cmd.ExecuteScalar()) == 1; } } }
    public void Dispose() { lock (_gate) _connection.Dispose(); }

    public (MockLoan Loan, bool Created) CreateLoan(ExternalLoanRequest request, string idempotencyKey)
    {
        lock (_gate)
        {
            using var tx = _connection.BeginTransaction();
            var knownId = ReadString("SELECT LoanId FROM CreationKeys WHERE Key=$key", tx, ("$key", idempotencyKey));
            if (knownId is not null && ReadLoan(knownId, tx) is { } known)
            {
                if (request.AggregateVersion > known.AggregateVersion)
                {
                    known = FromRequest(knownId, request);
                    WriteJson("UPDATE ExternalLoans SET Payload=$payload WHERE Id=$id", knownId, known, tx);
                    var updatedNames = request.BorrowerName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (ReadJson<MockBorrower>("SELECT Payload FROM Borrowers WHERE LoanId=$id", knownId, tx) is { } borrower) WriteJson("UPDATE Borrowers SET Payload=$payload WHERE LoanId=$id", knownId, borrower with { FirstName = updatedNames.FirstOrDefault() ?? "Demo", LastName = updatedNames.Skip(1).FirstOrDefault() ?? "Borrower", Email = request.BorrowerEmail }, tx);
                }
                tx.Commit();
                return (known, false);
            }
            var id = "MOCK-LOAN-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            var loan = FromRequest(id, request);
            var names = request.BorrowerName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            WriteJson("INSERT INTO ExternalLoans(Id,Payload) VALUES($id,$payload)", id, loan, tx);
            WriteJson("INSERT INTO Borrowers(LoanId,Payload) VALUES($id,$payload)", id, new MockBorrower("MOCK-BORROWER-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), id, names.FirstOrDefault() ?? "Demo", names.Skip(1).FirstOrDefault() ?? "Borrower", request.BorrowerEmail), tx);
            using (var key = _connection.CreateCommand()) { key.Transaction = tx; key.CommandText = "INSERT INTO CreationKeys(Key,LoanId) VALUES($key,$id)"; key.Parameters.AddWithValue("$key", idempotencyKey); key.Parameters.AddWithValue("$id", id); key.ExecuteNonQuery(); }
            tx.Commit();
            return (loan, true);
        }
    }

    public MockLoan? GetLoan(string id) { lock (_gate) return ReadLoan(id, null); }
    public MockLoan? UpdateLoan(string id, ExternalLoanRequest request)
    {
        lock (_gate)
        {
            var current = ReadLoan(id, null); if (current is null) return null;
            if (request.AggregateVersion < current.AggregateVersion) return current;
            var updated = FromRequest(id, request);
            using var tx = _connection.BeginTransaction(); WriteJson("UPDATE ExternalLoans SET Payload=$payload WHERE Id=$id", id, updated, tx); tx.Commit(); return updated;
        }
    }
    public MockBorrower? GetBorrower(string loanId) { lock (_gate) return ReadJson<MockBorrower>("SELECT Payload FROM Borrowers WHERE LoanId=$id", loanId, null); }
    public MockBorrower? UpdateBorrower(string loanId, ExternalBorrowerUpdateRequest request)
    {
        lock (_gate)
        {
            var old = ReadJson<MockBorrower>("SELECT Payload FROM Borrowers WHERE LoanId=$id", loanId, null); if (old is null) return null;
            var updated = old with { FirstName = request.FirstName, LastName = request.LastName, Email = request.Email };
            using var tx = _connection.BeginTransaction(); WriteJson("UPDATE Borrowers SET Payload=$payload WHERE LoanId=$id", loanId, updated, tx); tx.Commit(); return updated;
        }
    }
    public DocumentMetadataResponse AddDocument(string loanId, DocumentMetadataRequest request)
    {
        lock (_gate)
        {
            var document = new DocumentMetadataResponse("MOCK-DOC-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), loanId, request.FileName, request.DocumentType, request.SizeBytes, request.Description, DateTime.UtcNow);
            using var tx = _connection.BeginTransaction(); using var command = _connection.CreateCommand(); command.Transaction = tx; command.CommandText = "INSERT INTO Documents(Id,LoanId,Payload) VALUES($id,$loan,$payload)"; command.Parameters.AddWithValue("$id", document.DocumentId); command.Parameters.AddWithValue("$loan", loanId); command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(document, JsonOptions)); command.ExecuteNonQuery(); tx.Commit(); return document;
        }
    }
    public IReadOnlyList<DocumentMetadataResponse> GetDocuments(string loanId)
    {
        lock (_gate) { using var command = _connection.CreateCommand(); command.CommandText = "SELECT Payload FROM Documents WHERE LoanId=$id ORDER BY rowid"; command.Parameters.AddWithValue("$id", loanId); using var reader = command.ExecuteReader(); var values = new List<DocumentMetadataResponse>(); while (reader.Read()) values.Add(JsonSerializer.Deserialize<DocumentMetadataResponse>(reader.GetString(0), JsonOptions)!); return values; }
    }

    private MockLoan? ReadLoan(string id, SqliteTransaction? tx) => ReadJson<MockLoan>("SELECT Payload FROM ExternalLoans WHERE Id=$id", id, tx);
    private T? ReadJson<T>(string sql, string id, SqliteTransaction? tx) { using var command = _connection.CreateCommand(); command.Transaction = tx; command.CommandText = sql; command.Parameters.AddWithValue("$id", id); var payload = command.ExecuteScalar() as string; return payload is null ? default : JsonSerializer.Deserialize<T>(payload, JsonOptions); }
    private string? ReadString(string sql, SqliteTransaction tx, (string Name, string Value) parameter) { using var command = _connection.CreateCommand(); command.Transaction = tx; command.CommandText = sql; command.Parameters.AddWithValue(parameter.Name, parameter.Value); return command.ExecuteScalar() as string; }
    private void WriteJson<T>(string sql, string id, T value, SqliteTransaction tx) { using var command = _connection.CreateCommand(); command.Transaction = tx; command.CommandText = sql; command.Parameters.AddWithValue("$id", id); command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(value, JsonOptions)); command.ExecuteNonQuery(); }

    private static MockLoan FromRequest(string id, ExternalLoanRequest request) => new(id, request.InternalLoanId, request.LoanNumber, request.BorrowerName, request.BorrowerEmail, request.Principal, request.InterestRate, request.TermMonths, request.PropertyAddress, request.Status, DateTime.UtcNow, request.AggregateVersion);
}

public enum MockFaultMode { TooManyRequests, InternalServerError, ServiceUnavailable, Timeout, BadRequest }

public sealed class MockFaultPlan
{
    private readonly object _gate = new();
    private MockFaultMode? _mode;
    private int _remaining;
    private int _timeoutSeconds = 12;
    public FaultPlanResponse Snapshot { get { lock (_gate) return new(_mode?.ToString(), _remaining, _timeoutSeconds); } }
    public FaultPlanResponse Configure(MockFaultMode mode, int count, int timeoutSeconds)
    {
        lock (_gate) { _mode = mode; _remaining = count; _timeoutSeconds = timeoutSeconds; return new(_mode.ToString(), _remaining, _timeoutSeconds); }
    }
    public void Reset() { lock (_gate) { _mode = null; _remaining = 0; } }
    public bool TryConsume(out MockFaultMode mode, out int timeoutSeconds)
    {
        lock (_gate)
        {
            timeoutSeconds = _timeoutSeconds;
            if (_mode is null || _remaining <= 0) { mode = default; return false; }
            mode = _mode.Value; _remaining--;
            if (_remaining == 0) _mode = null;
            return true;
        }
    }
}

public sealed class MockAuthMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, MockTokenRegistry tokens)
    {
        var path = context.Request.Path;
        if (HttpMethods.IsGet(context.Request.Method) && (path == "/health" || path == "/health/ready" || path == "/api/info") || path.StartsWithSegments("/swagger") || path == "/oauth/token")
        {
            await next(context); return;
        }
        var header = context.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && tokens.IsValid(header[7..])) { await next(context); return; }
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = 401, Title = "Bearer token missing or expired." }, context.RequestAborted);
    }
}

public sealed class MockFaultMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, MockFaultPlan plan, IWebHostEnvironment environment)
    {
        var path = context.Request.Path;
        if (!environment.IsDevelopment() || !path.StartsWithSegments("/api") || path.StartsWithSegments("/api/dev/faults") || !plan.TryConsume(out var mode, out var timeoutSeconds))
        {
            await next(context); return;
        }
        if (mode == MockFaultMode.Timeout)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(timeoutSeconds), context.RequestAborted); }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { return; }
            context.Response.StatusCode = StatusCodes.Status408RequestTimeout;
            return;
        }
        var status = mode switch
        {
            MockFaultMode.TooManyRequests => StatusCodes.Status429TooManyRequests,
            MockFaultMode.InternalServerError => StatusCodes.Status500InternalServerError,
            MockFaultMode.ServiceUnavailable => StatusCodes.Status503ServiceUnavailable,
            MockFaultMode.BadRequest => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError
        };
        if (status == StatusCodes.Status429TooManyRequests) context.Response.Headers.RetryAfter = "1";
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = status, Title = $"Development fault injection: HTTP {status}." }, context.RequestAborted);
    }
}
