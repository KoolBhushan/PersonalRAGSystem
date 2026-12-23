using System.Text.Json;
using PersonalRAGSystem.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PersonalRAGSystem.Infrastructure.Persistence.Configurations;

internal sealed class KnowledgeDocumentConfiguration : IEntityTypeConfiguration<KnowledgeDocument>
{
    public void Configure(EntityTypeBuilder<KnowledgeDocument> builder)
    {
        builder.ToTable("Documents");
        builder.HasKey(d => d.Id);

        builder.Property(d => d.Title).HasMaxLength(300).IsRequired();
        builder.Property(d => d.FileName).HasMaxLength(300).IsRequired();
        builder.Property(d => d.SourcePath).HasMaxLength(1024).IsRequired();
        builder.HasIndex(d => d.SourcePath).IsUnique();

        builder.Property(d => d.ContentHash).HasMaxLength(128).IsRequired();
        builder.Property(d => d.FailureReason).HasMaxLength(1000);
        builder.Property(d => d.EmbeddingProvider).HasMaxLength(100);
        builder.Property(d => d.EmbeddingModel).HasMaxLength(200);
        builder.Property(d => d.EmbeddingModelVersion).HasMaxLength(100);
        builder.Property(d => d.EmbeddingConfigKey).HasMaxLength(350);

        var rolesComparer = new ValueComparer<List<string>>(
            (c1, c2) => (c1 ?? new List<string>()).SequenceEqual(c2 ?? new List<string>(), StringComparer.OrdinalIgnoreCase),
            c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.ToLowerInvariant().GetHashCode())),
            c => c.ToList());

        builder.Property<List<string>>("_allowedRoles")
            .HasColumnName("AllowedRolesJson")
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => string.IsNullOrWhiteSpace(v)
                    ? new List<string>()
                    : JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>())
            .Metadata.SetValueComparer(rolesComparer);

        builder.Ignore(d => d.AllowedRoles);

        builder.HasMany(d => d.Chunks)
            .WithOne()
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(d => d.Chunks)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("DocumentChunks");
        builder.HasKey(c => c.Id);

        builder.Property(c => c.SectionReference).HasMaxLength(300).IsRequired();
        builder.Property(c => c.Content).IsRequired();
        builder.HasIndex(c => c.DocumentId);
    }
}

internal sealed class VectorEntryConfiguration : IEntityTypeConfiguration<VectorEntryEntity>
{
    public void Configure(EntityTypeBuilder<VectorEntryEntity> builder)
    {
        builder.ToTable("VectorEntries");
        builder.HasKey(v => v.ChunkId);

        builder.Property(v => v.DocumentTitle).HasMaxLength(300).IsRequired();
        builder.Property(v => v.SectionReference).HasMaxLength(300).IsRequired();
        builder.Property(v => v.Content).IsRequired();
        builder.Property(v => v.EmbeddingBlob).IsRequired();
        builder.Property(v => v.EmbeddingConfigKey).HasMaxLength(350);
        builder.HasIndex(v => v.DocumentId);
    }
}
