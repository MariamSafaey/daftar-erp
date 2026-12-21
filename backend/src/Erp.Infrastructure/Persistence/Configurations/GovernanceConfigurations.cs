using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Infrastructure.Persistence.Configurations;

public class ApprovalRequestConfiguration : IEntityTypeConfiguration<ApprovalRequest>
{
    public void Configure(EntityTypeBuilder<ApprovalRequest> builder)
    {
        builder.ToTable("ApprovalRequests");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.EntityType).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Action).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Comments).HasMaxLength(500);
        builder.Property(x => x.DecisionComments).HasMaxLength(500);
        builder.Property(x => x.PayloadJson).HasMaxLength(4000);
        builder.Property(x => x.ReasonCode).HasMaxLength(64);
        builder.Property(x => x.DetailsJson).HasMaxLength(2000);

        // Status is part of the optimistic concurrency check on every provider, not only SQL Server. It
        // turns the decision into "UPDATE ... WHERE Id = @id AND Status = Pending", so a second decision
        // affects zero rows instead of applying the queued stock adjustment a second time. RowVersion
        // (configured in AppDbContext) adds the database's own stamp on SQL Server on top of that.
        builder.Property(x => x.Status).IsConcurrencyToken();

        builder.HasIndex(x => new { x.Status, x.CreatedAt });
        builder.HasIndex(x => new { x.EntityType, x.EntityId });

        builder.HasOne(x => x.RequestedBy).WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.ReviewedBy).WithMany().HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Action).IsRequired().HasMaxLength(32);
        builder.Property(x => x.EntityName).IsRequired().HasMaxLength(128);
        builder.Property(x => x.EntityId).HasMaxLength(64);
        builder.Property(x => x.OldValuesJson).HasMaxLength(8000);
        builder.Property(x => x.NewValuesJson).HasMaxLength(8000);
        builder.Property(x => x.IpAddress).HasMaxLength(64);
        builder.Property(x => x.TraceId).HasMaxLength(128);

        builder.HasIndex(x => new { x.EntityName, x.EntityId });
        builder.HasIndex(x => x.Timestamp);
        builder.HasIndex(x => x.UserId);
    }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Title).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Body).IsRequired().HasMaxLength(1000);
        builder.Property(x => x.ReasonCode).HasMaxLength(64);
        builder.Property(x => x.DetailsJson).HasMaxLength(2000);

        builder.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });
    }
}

public class ProcessedEventConfiguration : IEntityTypeConfiguration<ProcessedEvent>
{
    public void Configure(EntityTypeBuilder<ProcessedEvent> builder)
    {
        builder.ToTable("ProcessedEvents");
        builder.HasKey(x => x.EventId);
        builder.Property(x => x.EventId).HasMaxLength(64);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(128);
    }
}
