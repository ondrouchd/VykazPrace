using Microsoft.Extensions.Logging;
using Moq;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Unit")]
public sealed class AuditLogTests
{
    [Fact]
    public void Record_LogsStructuredIdentifiersAndAction()
    {
        var logger = new Mock<ILogger<AuditLog>>();
        var actor = Guid.NewGuid();
        var entity = Guid.NewGuid();
        new AuditLog(logger.Object).Record("WorkEntryCreated", actor, entity);
        logger.Verify(log => log.Log(
            LogLevel.Information, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => Render(state).Contains("WorkEntryCreated") &&
                Render(state).Contains(actor.ToString()) && Render(state).Contains(entity.ToString())),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public void LoginRejected_IsWarningWithoutUserSuppliedSecrets()
    {
        var logger = new Mock<ILogger<AuditLog>>();
        new AuditLog(logger.Object).LoginRejected();
        logger.Verify(log => log.Log(
            LogLevel.Warning, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => Render(state) == "Authentication rejected"),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public void Report_LogsPeriodAndRowCount()
    {
        var logger = new Mock<ILogger<AuditLog>>();
        new AuditLog(logger.Object).Report(Guid.NewGuid(), Guid.NewGuid(), 2026, 10, 7);
        logger.Verify(log => log.Log(
            LogLevel.Information, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => Render(state).Contains("2026-10, 7 rows")),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    private static string Render(object? state) => state?.ToString() ?? "";
}
