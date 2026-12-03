using DogsService.Infrastructure.DbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DogsService.Infrastructure.Configurations;

public sealed class CatalogOutboxConfiguration : IEntityTypeConfiguration<CatalogOutboxMessage>
{
    public void Configure(EntityTypeBuilder<CatalogOutboxMessage> builder)
    {
        builder.ToTable("CatalogOutbox");
        builder.HasKey(message => message.Id);
        builder.HasIndex(message => message.EventId).IsUnique();
        builder.Property(message => message.EventType).HasMaxLength(100);
    }
}
