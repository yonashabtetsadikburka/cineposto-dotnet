using Microsoft.EntityFrameworkCore;

namespace CinePosto.Infrastructure.Persistence;

/// <summary>Entity Framework context holding cinemas, films and showings.</summary>
public sealed class CinePostoDbContext : DbContext
{
    /// <summary>Creates a context with the given options.</summary>
    public CinePostoDbContext(DbContextOptions<CinePostoDbContext> options)
        : base(options)
    {
    }

    internal DbSet<CinemaEntity> Cinemas => Set<CinemaEntity>();

    internal DbSet<FilmEntity> Films => Set<FilmEntity>();

    internal DbSet<ShowingEntity> Showings => Set<ShowingEntity>();

    internal DbSet<FilmAliasEntity> FilmAliases => Set<FilmAliasEntity>();

    internal DbSet<PosterSizeEntity> PosterSizes => Set<PosterSizeEntity>();

    internal DbSet<ScrapeFailureEntity> ScrapeFailures => Set<ScrapeFailureEntity>();

    internal DbSet<ImageEntity> Images => Set<ImageEntity>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CinemaEntity>(entity =>
        {
            entity.ToTable("cinemas");
            entity.HasKey(c => c.Slug);
            entity.Property(c => c.Slug).HasMaxLength(100);
            entity.Property(c => c.Name).HasMaxLength(200);
            entity.Property(c => c.City).HasMaxLength(100);
            entity.Property(c => c.Address).HasMaxLength(300);
            entity.Property(c => c.Region).HasMaxLength(100);
            entity.Property(c => c.Province).HasMaxLength(100);
            entity.Property(c => c.Website).HasMaxLength(500);
            entity.Property(c => c.Chain).HasMaxLength(50);
        });

        modelBuilder.Entity<FilmEntity>(entity =>
        {
            entity.ToTable("films");
            entity.HasKey(f => f.Id);
            entity.Property(f => f.Title).HasMaxLength(300);
            entity.Property(f => f.TitleNormalized).HasMaxLength(300);
            entity.Property(f => f.TitleKey).HasMaxLength(300);
            entity.HasIndex(f => f.TitleKey).IsUnique();

            // SQLite treats every null as distinct, so rows without a slug yet do not break the unique index.
            entity.Property(f => f.Slug).HasMaxLength(100);
            entity.HasIndex(f => f.Slug).IsUnique();
            entity.HasIndex(f => f.TmdbId);
        });

        modelBuilder.Entity<FilmAliasEntity>(entity =>
        {
            entity.ToTable("film_aliases");
            entity.HasKey(a => a.TitleKey);
            entity.Property(a => a.TitleKey).HasMaxLength(300);
            entity.HasOne(a => a.Film).WithMany().HasForeignKey(a => a.FilmId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(a => a.FilmId);
        });

        modelBuilder.Entity<ShowingEntity>(entity =>
        {
            entity.ToTable("showings");
            entity.HasKey(s => s.Id);
            entity.HasOne(s => s.Film).WithMany().HasForeignKey(s => s.FilmId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(s => s.Cinema).WithMany().HasForeignKey(s => s.CinemaSlug).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => new { s.CinemaSlug, s.Date });
            entity.HasIndex(s => s.Date);
            entity.HasIndex(s => s.FilmId);
        });

        modelBuilder.Entity<PosterSizeEntity>(entity =>
        {
            entity.ToTable("poster_sizes");
            entity.HasKey(p => p.Url);
            entity.Property(p => p.Url).HasMaxLength(2000);
        });

        modelBuilder.Entity<ImageEntity>(entity =>
        {
            entity.ToTable("images");
            entity.HasKey(i => i.Url);
            entity.Property(i => i.Url).HasMaxLength(2000);
            entity.Property(i => i.Key).HasMaxLength(64);
            entity.Property(i => i.ContentType).HasMaxLength(32);
            entity.HasIndex(i => i.Key);
        });

        modelBuilder.Entity<ScrapeFailureEntity>(entity =>
        {
            entity.ToTable("scrape_failures");
            entity.HasKey(f => f.Id);
            entity.HasIndex(f => new { f.CinemaSlug, f.OccurredAtUtc });
            entity.Property(f => f.Url).HasMaxLength(2000);
            entity.Property(f => f.Detail).HasMaxLength(Persistence.ScrapeFailures.MaxDetailLength);
        });
    }
}
