using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MortgageFlow.LoanService.Domain;

namespace MortgageFlow.LoanService.Services;

public sealed record LoanOutboxEvent(int SchemaVersion, Guid EventId, string EventType, int AggregateId, long AggregateVersion, DateTime OccurredAtUtc, string CorrelationId);

public static class LoanVersion
{
    public static long FromRowVersion(byte[] rowVersion)
    {
        if (rowVersion.Length != 8) throw new InvalidOperationException("SQL Server rowversion must be exactly 8 bytes.");
        return checked((long)BinaryPrimitives.ReadUInt64BigEndian(rowVersion));
    }
}

public interface IOutboxMessageFactory
{
    OutboxMessage Create(string eventType, int loanId, long aggregateVersion, string correlationId);
}

public sealed class OutboxMessageFactory(IOptions<OutboxDispatcherOptions> options) : IOutboxMessageFactory
{
    public OutboxMessage Create(string eventType, int loanId, long aggregateVersion, string correlationId)
    {
        var now = DateTime.UtcNow;
        var eventId = Guid.NewGuid();
        var safeCorrelation = Guid.TryParse(correlationId, out var parsed) ? parsed.ToString("D") : Guid.NewGuid().ToString("D");
        var contract = new LoanOutboxEvent(1, eventId, eventType, loanId, aggregateVersion, now, safeCorrelation);
        return new OutboxMessage
        {
            EventId = eventId, EventType = eventType, AggregateId = loanId, AggregateVersion = aggregateVersion,
            Payload = JsonSerializer.Serialize(contract), Status = OutboxStatus.Pending,
            MaxAttempts = options.Value.MaxAttempts, CreatedAt = now, UpdatedAt = now, CorrelationId = safeCorrelation
        };
    }
}
