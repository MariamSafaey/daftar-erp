using Erp.Application.DTOs.Governance;
using Erp.Application.Services;
using Erp.Domain.Approvals;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erp.UnitTests.Services;

/// <summary>
/// A notification carries the same reason code and facts as the approval it is about, so a client renders
/// the sentence in the reader's language instead of parsing the English title and body.
/// </summary>
public class NotificationPayloadTests
{
    private static ApprovalService Approvals(TestDb db, FakeNotifications notifications) =>
        new(db.Uow, notifications, new FakeBus(), db.CurrentUser, new FakeCache(), db.Clock,
            NullLogger<ApprovalService>.Instance);

    private static NotificationService Notifications(TestDb db) =>
        new(db.Uow, new RecordingPublisher(), db.CurrentUser, db.Clock, NullLogger<NotificationService>.Instance);

    private sealed class RecordingPublisher : Erp.Application.Common.Interfaces.INotificationPublisher
    {
        public List<Notification> Published { get; } = new();

        public Task PublishAsync(Notification notification, CancellationToken ct = default)
        {
            Published.Add(notification);
            return Task.CompletedTask;
        }
    }

    private static async Task<Guid> SeedUserAsync(TestDb db, string email = "requester@erp.local")
    {
        var id = Guid.NewGuid();
        db.Context.Users.Add(new User
        {
            Id = id, Email = email, FullName = "Requester Person", PasswordHash = "x", IsActive = true
        });
        await db.Context.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task RaisingARequest_PushesTheReasonCodeAndFactsWithTheNotification()
    {
        using var db = new TestDb();
        var requester = await SeedUserAsync(db);
        db.CurrentUser.UserId = requester;
        var notifications = new FakeNotifications();

        await Approvals(db, notifications).RequestAsync(
            nameof(StockItem), Guid.NewGuid(), "stock.adjust", "{}", null, requester,
            ApprovalRequirement.NotRequired,
            new ApprovalDetails("stock.adjust.large_correction",
                new Dictionary<string, string?> { ["quantity"] = "-70", ["productSku"] = "STA-1002" }));

        var payload = Assert.Single(notifications.Payloads);
        Assert.Equal("stock.adjust.large_correction", payload.ReasonCode);
        Assert.Equal("-70", payload.Details!["quantity"]);
        Assert.Equal("STA-1002", payload.Details["productSku"]);

        // The English title and body are still there for anything that renders them as text.
        Assert.Contains("Approval needed", notifications.SentToRoles[0].Title);
    }

    private static async Task<Guid> SeedReviewerAsync(TestDb db, string fullName)
    {
        var id = Guid.NewGuid();
        db.Context.Users.Add(new User
        {
            Id = id, Email = $"reviewer-{id:N}@erp.local", FullName = fullName, PasswordHash = "x", IsActive = true
        });
        await db.Context.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task ApprovingARequest_TellsTheRequesterTheDecisionAndWhoMadeIt()
    {
        using var db = new TestDb();
        var requester = await SeedUserAsync(db);
        var reviewer = await SeedReviewerAsync(db, "Mona Manager");
        var notifications = new FakeNotifications();
        db.CurrentUser.UserId = requester;

        var approval = await Approvals(db, notifications).RequestAsync(
            nameof(Order), Guid.NewGuid(), "order.discount", "{}", null, requester,
            ApprovalRequirement.NotRequired,
            new ApprovalDetails("order.discount.over_ceiling",
                new Dictionary<string, string?> { ["orderNumber"] = "ORD-202612-00001" }));

        db.CurrentUser.UserId = reviewer;
        await Approvals(db, notifications).ApproveAsync(approval.Id, new DecideApprovalRequest("ok"));

        var decided = notifications.Payloads.Last();
        Assert.Equal("order.discount.over_ceiling", decided.ReasonCode);
        Assert.Equal("ORD-202612-00001", decided.Details!["orderNumber"]);
        Assert.Equal("approved", decided.Details["decision"]);
        Assert.Equal("Mona Manager", decided.Details["decidedBy"]);
    }

    [Fact]
    public async Task RejectingARequest_CarriesTheOtherDecisionValue()
    {
        using var db = new TestDb();
        var requester = await SeedUserAsync(db);
        var reviewer = await SeedReviewerAsync(db, "Omar Supervisor");
        var notifications = new FakeNotifications();
        db.CurrentUser.UserId = requester;

        var approval = await Approvals(db, notifications).RequestAsync(
            nameof(StockItem), Guid.NewGuid(), "stock.adjust", "{}", null, requester,
            ApprovalRequirement.NotRequired,
            new ApprovalDetails("stock.adjust.large_correction",
                new Dictionary<string, string?> { ["quantity"] = "-70" }));

        db.CurrentUser.UserId = reviewer;
        await Approvals(db, notifications).RejectAsync(approval.Id, new DecideApprovalRequest("no report"));

        var decided = notifications.Payloads.Last();
        Assert.Equal("rejected", decided.Details!["decision"]);
        Assert.Equal("Omar Supervisor", decided.Details["decidedBy"]);
        // The facts of the request survive alongside the outcome.
        Assert.Equal("-70", decided.Details["quantity"]);
    }

    [Fact]
    public async Task TheStoredNotification_KeepsTheCodeAndFactsForTheInbox()
    {
        using var db = new TestDb();
        var userId = await SeedUserAsync(db);
        db.CurrentUser.UserId = userId;

        var sent = await Notifications(db).SendAsync(userId, "Approval needed: stock.adjust",
            "Sara raised a request for StockItem.", NotificationType.ApprovalRequested,
            "stock.adjust.large_correction",
            new Dictionary<string, string?> { ["quantity"] = "-70", ["warehouseCode"] = "CAI-W1" });

        Assert.Equal("stock.adjust.large_correction", sent.ReasonCode);
        Assert.Equal("CAI-W1", sent.Details!["warehouseCode"]);

        var inbox = await Notifications(db).GetMineAsync(new NotificationQuery());
        var row = Assert.Single(inbox.Items);
        Assert.Equal("stock.adjust.large_correction", row.ReasonCode);
        Assert.Equal("-70", row.Details!["quantity"]);
        Assert.Equal("Sara raised a request for StockItem.", row.Body);
    }
}
