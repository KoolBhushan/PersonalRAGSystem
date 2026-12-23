using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace PersonalRAGSystem.Infrastructure.Persistence.Repositories;

public sealed class SqliteDocumentRepository : IDocumentRepository
{
    private readonly KnowledgeDbContext _dbContext;

    public SqliteDocumentRepository(KnowledgeDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<KnowledgeDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        _dbContext.Documents
            .Include(d => d.Chunks)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<KnowledgeDocument?> GetBySourcePathAsync(string sourcePath, CancellationToken cancellationToken) =>
        _dbContext.Documents
            .Include(d => d.Chunks)
            .FirstOrDefaultAsync(d => d.SourcePath == sourcePath, cancellationToken);

    public Task<KnowledgeDocument?> GetByContentHashAsync(string contentHash, CancellationToken cancellationToken) =>
        _dbContext.Documents
            .Include(d => d.Chunks)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.ContentHash == contentHash && d.Status == DocumentStatus.Indexed, cancellationToken);

    public async Task<IReadOnlyList<KnowledgeDocument>> ListAllAsync(CancellationToken cancellationToken) =>
        await _dbContext.Documents
            .Include(d => d.Chunks)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetAuthorizedDocumentIdsAsync(
        UserContext user,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        var rows = await _dbContext.Documents
            .AsNoTracking()
            .Where(d => d.Status == DocumentStatus.Indexed)
            .Select(d => new
            {
                d.Id,
                AllowedRoles = EF.Property<List<string>>(d, "_allowedRoles")
            })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => user.HasAccessTo(r.AllowedRoles))
            .Select(r => r.Id)
            .ToArray();
    }

    public async Task AddAsync(KnowledgeDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        await _dbContext.Documents.AddAsync(document, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(KnowledgeDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        // Remove any prior chunks in DB so re-indexing never leaves stale rows.
        var existingChunks = await _dbContext.Chunks
            .Where(c => c.DocumentId == document.Id)
            .ToListAsync(cancellationToken);

        var currentChunkIds = document.Chunks.Select(c => c.Id).ToHashSet();
        var staleChunks = existingChunks.Where(c => !currentChunkIds.Contains(c.Id)).ToList();
        if (staleChunks.Count > 0)
            _dbContext.Chunks.RemoveRange(staleChunks);

        var newChunks = document.Chunks.Where(c => existingChunks.All(ec => ec.Id != c.Id)).ToList();
        if (newChunks.Count > 0)
            await _dbContext.Chunks.AddRangeAsync(newChunks, cancellationToken);

        _dbContext.Documents.Update(document);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await _dbContext.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
            return;

        _dbContext.Documents.Remove(document);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
