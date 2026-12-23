using DiscordEventService.Data.Entities.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DiscordEventService.Data.Configurations;

internal sealed class GatewayFrameEntityConfiguration : IEntityTypeConfiguration<GatewayFrameEntity>
{
    public void Configure(EntityTypeBuilder<GatewayFrameEntity> builder)
    {
        builder.HasIndex(f => new { f.EventName, f.ReceivedAtUtc });
        builder.HasIndex(f => f.ReceivedAtUtc);

        builder.Property(f => f.EventName).HasMaxLength(100);

        // text, not jsonb: jsonb rejects \u0000, and it does not keep what Discord wrote.
        builder.Property(f => f.PayloadJson).HasColumnType("text");
    }
}
