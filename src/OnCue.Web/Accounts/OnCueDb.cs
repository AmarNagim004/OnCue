using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace OnCue.Web.Accounts;

/// <summary>An OnCue account. The email is the user name.</summary>
public sealed class OnCueUser : IdentityUser
{
    /// <summary>The last version handed out for this account's documents (each accepted change gets the next one).</summary>
    public long SyncVersion { get; set; }
}

/// <summary>
/// The newest version of one of a user's documents: the same JSON the devices store locally, or a tombstone.
/// Calendar links (collection <c>secrets</c>) are encrypted with ASP.NET Data Protection before they're stored.
/// </summary>
public sealed class SyncDocument
{
    public required string UserId { get; set; }

    public required string Collection { get; set; }

    public required string DocId { get; set; }

    public string? Json { get; set; }

    public bool Deleted { get; set; }

    public long Version { get; set; }

    /// <summary>The document's own <c>updatedAt</c> (or when it was deleted), UTC ticks. Null when it has none.</summary>
    public long? ChangedAtTicks { get; set; }

    /// <summary>The device that wrote this version (its pulls skip it).</summary>
    public string? Origin { get; set; }

    public long ServerTicks { get; set; }
}

public sealed class OnCueDb(DbContextOptions<OnCueDb> options) : IdentityDbContext<OnCueUser>(options)
{
    public DbSet<SyncDocument> Documents => Set<SyncDocument>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<SyncDocument>(d =>
        {
            d.ToTable("SyncDocuments");
            d.HasKey(x => new { x.UserId, x.Collection, x.DocId });
            d.HasIndex(x => new { x.UserId, x.Version });
            d.Property(x => x.Collection).HasMaxLength(32);
            d.Property(x => x.DocId).HasMaxLength(SyncLimits.MaxIdLength);
            d.Property(x => x.Origin).HasMaxLength(64);
            d.HasOne<OnCueUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public static class SyncLimits
{
    public const int MaxIdLength = 200;
    public const int MaxJsonLength = 512 * 1024;
    public const int MaxChangesPerPush = 1000;
    public const int MaxPullLimit = 1000;
}
