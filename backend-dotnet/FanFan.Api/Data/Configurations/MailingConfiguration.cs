using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FanFan.Api.Data;

internal sealed class MailingConfiguration : IEntityTypeConfiguration<MailingEntity>
{
    public void Configure(EntityTypeBuilder<MailingEntity> entity)
    {
        entity.ToTable(table =>
        {
            table.HasCheckConstraint("CK_Mailings_TotalCount_NonNegative", "\"TotalCount\" >= 0");
        });

        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        entity.Property(x => x.RolesJson).HasColumnType("jsonb");
        entity.Property(x => x.TotalCount).HasDefaultValue(0);
        entity.Property(x => x.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(x => x.UpdatedAt).HasDefaultValueSql("now()");
        entity.HasIndex(x => x.ByUserId);
        entity.HasIndex(x => new { x.CreatedAt, x.Id }).IsDescending(true, true);

        entity
            .HasOne(x => x.ByUser)
            .WithMany()
            .HasForeignKey(x => x.ByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
