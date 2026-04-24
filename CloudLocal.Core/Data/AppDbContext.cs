using System;
using System.IO;
using CloudLocal.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace CloudLocal.Core.Data;

/// <summary>
/// SQLite database context for CloudLocal file index and transfer history.
/// </summary>
public class AppDbContext : DbContext
{
    public DbSet<SharedFile> SharedFiles => Set<SharedFile>();
    public DbSet<TransferRecord> TransferRecords => Set<TransferRecord>();

    private readonly string _dbPath;

    public AppDbContext()
    {
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudLocal");
        Directory.CreateDirectory(appData);
        _dbPath = Path.Combine(appData, "cloudlocal.db");
    }

    public AppDbContext(string dbPath)
    {
        _dbPath = dbPath;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder options)
    {
        if (!options.IsConfigured)
        {
            options.UseSqlite($"Data Source={_dbPath}");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // SharedFile indexes
        modelBuilder.Entity<SharedFile>(entity =>
        {
            entity.HasIndex(e => e.Sha256Hash);
            entity.HasIndex(e => e.FilePath).IsUnique();
            entity.HasIndex(e => e.Category);
        });

        // TransferRecord indexes
        modelBuilder.Entity<TransferRecord>(entity =>
        {
            entity.HasIndex(e => e.FileId);
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => e.StartedAt);
        });
    }
}
