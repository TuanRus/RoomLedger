using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RoomLedger.Core.Domain;

namespace RoomLedger.Infrastructure.Persistence.Configurations;

/**
 * Cấu hình bảng property.
 *
 * @author Tuấn
 * @version 1.1
 */
public class PropertyConfiguration : IEntityTypeConfiguration<Property>
{
    public void Configure(EntityTypeBuilder<Property> b)
    {
        b.ConfigureAuditable();
        b.Property(e => e.Version).IsRowVersion().HasColumnName("xmin");
        b.Property(e => e.Name).HasMaxLength(100).IsRequired();
        b.Property(e => e.Address).HasMaxLength(255).IsRequired();
        b.Property(e => e.PaymentDueDay).HasDefaultValue(Property.DefaultPaymentDueDay);
        b.ToTable(t => t.HasCheckConstraint("ck_property_payment_due_day", "payment_due_day BETWEEN 1 AND 28"));
        b.HasIndex(e => new { e.LandlordId, e.CreatedAt, e.Id }).HasDatabaseName("ix_property_landlord_id_created_at");
        b.HasMany(e => e.Rooms).WithOne(r => r.Property).HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.Restrict);
    }
}
