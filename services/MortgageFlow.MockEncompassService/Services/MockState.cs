using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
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

public sealed class MockExternalState
{
    private readonly object _gate = new();
    private readonly Dictionary<string, MockLoan> _loans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _idempotency = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MockBorrower> _borrowers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DocumentMetadataResponse> _documents = new(StringComparer.Ordinal);

    public (MockLoan Loan, bool Created) CreateLoan(ExternalLoanRequest request, string idempotencyKey)
    {
        lock (_gate)
        {
            if (_idempotency.TryGetValue(idempotencyKey, out var knownId) && _loans.TryGetValue(knownId, out var known))
            {
                if (request.AggregateVersion > known.AggregateVersion)
                {
                    known = FromRequest(knownId, request);
                    _loans[knownId] = known;
                    var updatedNames = request.BorrowerName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (_borrowers.TryGetValue(knownId, out var borrower)) _borrowers[knownId] = borrower with { FirstName = updatedNames.FirstOrDefault() ?? "Demo", LastName = updatedNames.Skip(1).FirstOrDefault() ?? "Borrower", Email = request.BorrowerEmail };
                }
                return (known, false);
            }
            var id = "MOCK-LOAN-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            var loan = FromRequest(id, request);
            var names = request.BorrowerName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            _loans[id] = loan;
            _idempotency[idempotencyKey] = id;
            _borrowers[id] = new MockBorrower("MOCK-BORROWER-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), id, names.FirstOrDefault() ?? "Demo", names.Skip(1).FirstOrDefault() ?? "Borrower", request.BorrowerEmail);
            return (loan, true);
        }
    }

    public MockLoan? GetLoan(string id) { lock (_gate) return _loans.GetValueOrDefault(id); }
    public MockLoan? UpdateLoan(string id, ExternalLoanRequest request)
    {
        lock (_gate)
        {
            if (!_loans.TryGetValue(id, out var current)) return null;
            if (request.AggregateVersion < current.AggregateVersion) return current;
            var updated = FromRequest(id, request);
            _loans[id] = updated; return updated;
        }
    }
    public MockBorrower? GetBorrower(string loanId) { lock (_gate) return _borrowers.GetValueOrDefault(loanId); }
    public MockBorrower? UpdateBorrower(string loanId, ExternalBorrowerUpdateRequest request)
    {
        lock (_gate)
        {
            if (!_borrowers.TryGetValue(loanId, out var old)) return null;
            var updated = old with { FirstName = request.FirstName, LastName = request.LastName, Email = request.Email };
            _borrowers[loanId] = updated; return updated;
        }
    }
    public DocumentMetadataResponse AddDocument(string loanId, DocumentMetadataRequest request)
    {
        lock (_gate)
        {
            var document = new DocumentMetadataResponse("MOCK-DOC-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(), loanId, request.FileName, request.DocumentType, request.SizeBytes, request.Description, DateTime.UtcNow);
            _documents[document.DocumentId] = document; return document;
        }
    }
    public IReadOnlyList<DocumentMetadataResponse> GetDocuments(string loanId)
    {
        lock (_gate) return _documents.Values.Where(x => x.ExternalLoanId == loanId).OrderBy(x => x.CreatedAtUtc).ToArray();
    }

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
        if (HttpMethods.IsGet(context.Request.Method) && (path == "/health" || path == "/api/info") || path.StartsWithSegments("/swagger") || path == "/oauth/token")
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
