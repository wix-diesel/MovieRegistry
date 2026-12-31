using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MovieRegistry.Catalog.API.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    public class MovieDbContext : DbContext
    {
        /// <summary>旧個人データの不変な所有者対応。</summary>
        public DbSet<LegacyUserDataOwner> LegacyUserDataOwners { get; set; } = null!;
        /// <summary>フレンドへの公開に同意した利用者。</summary>
        public DbSet<MovieSharingConsent> MovieSharingConsents { get; set; } = null!;
        /// <summary>フレンドへの公開対象から除外する映画。</summary>
        public DbSet<MovieSharingExclusion> MovieSharingExclusions { get; set; } = null!;
        public DbSet<Person> Persons { get; set; } = null!;
        public DbSet<Genre> Genres { get; set; } = null!;
        public DbSet<Tag> Tags { get; set; } = null!;
        public DbSet<ExternalServiceId> ExternalIds { get; set; } = null!;
        public DbSet<Image> Images { get; set; } = null!;
        public DbSet<Series> Series { get; set; } = null!;
        public DbSet<Movie> Movies { get; set; }
        public DbSet<MovieCredit> MovieCredits { get; set; } = null!;
        public DbSet<MovieSeries> MovieSeries { get; set; } = null!;
        public DbSet<MovieTag> MovieTags { get; set; } = null!;
        public DbSet<PersonTag> PersonTags { get; set; } = null!;
        public DbSet<MovieGenre> MovieGenres { get; set; } = null!;
        public DbSet<ProductionCompany> ProductionCompanies { get; set; } = null!;
        public DbSet<MovieProductionCompany> MovieProductionCompanies { get; set; } = null!;
        /// <summary>本人だけが参照できる映画別のメモ。</summary>
        public DbSet<UserMovieMemo> UserMovieMemos => Set<UserMovieMemo>();
        public DbSet<UserMovieOwnership> UserMovieOwnerships { get; set; } = null!;
        public DbSet<UserMovieWishlist> UserMovieWishlists { get; set; } = null!;
        public DbSet<UserMovieReview> UserMovieReviews { get; set; } = null!;
        public DbSet<UserPersonReview> UserPersonReviews { get; set; } = null!;
        public DbSet<MovieReviewScore> MovieReviewScores { get; set; } = null!;
        public DbSet<MovieWatchProvider> MovieWatchProviders { get; set; } = null!;
        public DbSet<MovieWatchProviderState> MovieWatchProviderStates { get; set; } = null!;
        /// <summary>映画ごとのBS・CS放送予定。</summary>
        public DbSet<MovieBroadcastSchedule> MovieBroadcastSchedules { get; set; } = null!;

        public MovieDbContext(DbContextOptions<MovieDbContext> options)
            : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<LegacyUserDataOwner>(entity =>
            {
                entity.HasKey(x => x.AppUserId);
                entity.Property(x => x.AppUserId).ValueGeneratedNever();
                entity.HasIndex(x => x.DataOwnerId).IsUnique();
                entity.ToTable("LegacyUserDataOwners", table =>
                {
                    table.HasCheckConstraint("CK_LegacyUserDataOwners_AppUserId", "AppUserId <> '00000000-0000-0000-0000-000000000000'");
                    table.HasCheckConstraint("CK_LegacyUserDataOwners_DataOwnerId", "DataOwnerId <> '00000000-0000-0000-0000-000000000000'");
                });
            });

            modelBuilder.Entity<MovieSharingConsent>(entity =>
            {
                entity.HasKey(x => x.UserId);
                entity.Property(x => x.UserId).ValueGeneratedNever();
            });

            modelBuilder.Entity<MovieSharingExclusion>(entity =>
            {
                entity.HasKey(x => new { x.UserId, x.MovieId });
                entity.HasOne<Movie>().WithMany().HasForeignKey(x => x.MovieId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CatalogImportCommit>(entity =>
            {
                entity.ToTable("CatalogImportCommits");
                entity.HasKey(item => new { item.TaskId, item.ItemIndex });
            });

            modelBuilder.Entity<BroadcastImportCommit>(entity =>
            {
                entity.ToTable("BroadcastImportCommits");
                entity.HasKey(item => item.TaskId);
                entity.Property(item => item.TaskId).ValueGeneratedNever();
                entity.Property(item => item.Outcome).IsRequired();
            });

            modelBuilder.Entity<MovieBroadcastSchedule>(entity =>
            {
                entity.Property(b => b.Band).HasMaxLength(2).IsRequired();
                entity.Property(b => b.ChannelName).HasMaxLength(100).IsRequired();
                entity.Property(b => b.ChannelNumber).HasMaxLength(16);
                entity.Property(b => b.Audio).HasMaxLength(16).IsRequired();
                entity.Property(b => b.Quality).HasMaxLength(20);
                entity.Property(b => b.ProgramUrl).HasMaxLength(2048);
                entity.HasIndex(b => new { b.MovieId, b.StartsAtUtc });
                entity.HasOne(b => b.Movie).WithMany().HasForeignKey(b => b.MovieId).OnDelete(DeleteBehavior.Cascade);
            });

            // MovieCredit: 複合キー
            modelBuilder.Entity<MovieCredit>()
                .HasKey(mc => new { mc.MovieId, mc.PersonId, mc.Role });

            // Enum を文字列でDBに保存する
            modelBuilder.Entity<MovieCredit>()
                .Property(mc => mc.Role)
                .HasConversion<string>();

            modelBuilder.Entity<Person>()
                .Property(p => p.Gender)
                .HasConversion<string>();

            modelBuilder.Entity<ExternalServiceId>()
                .Property(e => e.Provider)
                .HasConversion<string>();

            // Tag.Kind: Enum を文字列でDBに保存する
            modelBuilder.Entity<Tag>()
                .Property(t => t.Kind)
                .HasConversion<string>();

            // Tag: (Kind, Name) の複合一意インデックス
            modelBuilder.Entity<Tag>()
                .HasIndex(t => new { t.Kind, t.Name })
                .IsUnique();

            // Person と Tag の多対多関連（PersonTag 中間エンティティ経由）
            modelBuilder.Entity<Person>()
                .HasMany(p => p.Tags)
                .WithMany()
                .UsingEntity<PersonTag>(
                    rhs => rhs.HasOne(pt => pt.Tag).WithMany().HasForeignKey(pt => pt.TagId).OnDelete(DeleteBehavior.Cascade),
                    lhs => lhs.HasOne(pt => pt.Person).WithMany().HasForeignKey(pt => pt.PersonId).OnDelete(DeleteBehavior.Cascade),
                    join => join.HasKey(pt => new { pt.PersonId, pt.TagId }));

            // Movie.Countries: ISO 3166-1 Alpha-2 コードのリストを JSON 文字列としてカラムに保存
            var countriesConverter = new ValueConverter<List<CountryCode>, string>(
                v => JsonSerializer.Serialize(v.Select(c => c.ToString()), (JsonSerializerOptions?)null),
                v => ParseCountryCodes(v)
            );
            var countriesComparer = new ValueComparer<List<CountryCode>>(
                (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
                c => c == null ? 0 : c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())),
                c => c == null ? new List<CountryCode>() : c.ToList()
            );
            modelBuilder.Entity<Movie>()
                .Property(m => m.Countries)
                .HasConversion(countriesConverter, countriesComparer);

            // Movie.Languages: ISO 639-1 コードのリストを JSON 文字列としてカラムに保存
            var languagesConverter = new ValueConverter<List<LanguageCode>, string>(
                v => JsonSerializer.Serialize(v.Select(c => c.ToString()), (JsonSerializerOptions?)null),
                v => ParseLanguageCodes(v)
            );
            var languagesComparer = new ValueComparer<List<LanguageCode>>(
                (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
                c => c == null ? 0 : c.Aggregate(0, (a, v) => HashCode.Combine(a, v.GetHashCode())),
                c => c == null ? new List<LanguageCode>() : c.ToList()
            );
            modelBuilder.Entity<Movie>()
                .Property(m => m.Languages)
                .HasConversion(languagesConverter, languagesComparer);

            modelBuilder.Entity<Movie>()
                .HasMany(m => m.Series)
                .WithMany()
                .UsingEntity<MovieSeries>(
                    rhs => rhs.HasOne(ms => ms.Series).WithMany().HasForeignKey(ms => ms.SeriesId),
                    lhs => lhs.HasOne(ms => ms.Movie).WithMany().HasForeignKey(ms => ms.MovieId),
                    join => join.HasKey(ms => new { ms.MovieId, ms.SeriesId }));

            modelBuilder.Entity<Movie>()
                .HasMany(m => m.Tags)
                .WithMany()
                .UsingEntity<MovieTag>(
                    rhs => rhs.HasOne(mt => mt.Tag).WithMany().HasForeignKey(mt => mt.TagId),
                    lhs => lhs.HasOne(mt => mt.Movie).WithMany().HasForeignKey(mt => mt.MovieId),
                    join => join.HasKey(mt => new { mt.MovieId, mt.TagId }));

            modelBuilder.Entity<Movie>()
                .HasMany(m => m.Genres)
                .WithMany()
                .UsingEntity<MovieGenre>(
                    rhs => rhs.HasOne(mg => mg.Genre).WithMany().HasForeignKey(mg => mg.GenreId),
                    lhs => lhs.HasOne(mg => mg.Movie).WithMany().HasForeignKey(mg => mg.MovieId),
                    join => join.HasKey(mg => new { mg.MovieId, mg.GenreId }));

            modelBuilder.Entity<Movie>()
                .HasMany(m => m.ProductionCompanies)
                .WithMany()
                .UsingEntity<MovieProductionCompany>(
                    rhs => rhs.HasOne(mp => mp.ProductionCompany).WithMany().HasForeignKey(mp => mp.ProductionCompanyId),
                    lhs => lhs.HasOne(mp => mp.Movie).WithMany().HasForeignKey(mp => mp.MovieId),
                    join => join.HasKey(mp => new { mp.MovieId, mp.ProductionCompanyId }));

            // ProductionCompany.Name: 名前の一意制約
            modelBuilder.Entity<ProductionCompany>()
                .HasIndex(p => p.Name)
                .IsUnique();

            modelBuilder.Entity<Image>()
                .HasOne(i => i.Movie)
                .WithMany(m => m.Images)
                .HasForeignKey(i => i.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Image>()
                .HasOne(i => i.Person)
                .WithMany(p => p.Images)
                .HasForeignKey(i => i.PersonId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ExternalServiceId>()
                .HasOne(e => e.Person)
                .WithMany(p => p.ExternalIds)
                .HasForeignKey(e => e.PersonId)
                .OnDelete(DeleteBehavior.Cascade)
                .IsRequired(false);

            modelBuilder.Entity<ExternalServiceId>()
                .HasOne(e => e.Movie)
                .WithMany(m => m.ExternalIds)
                .HasForeignKey(e => e.MovieId)
                .OnDelete(DeleteBehavior.Cascade)
                .IsRequired(false);

            ConfigureMovieReviewScore(modelBuilder);
            ConfigureMovieWatchProvider(modelBuilder);
            modelBuilder.Entity<UserMovieMemo>(memo =>
            {
                memo.HasKey(m => new { m.UserId, m.MovieId });
                memo.Property(m => m.Memo).HasMaxLength(500).IsRequired();
                memo.HasOne<Movie>().WithMany().HasForeignKey(m => m.MovieId).OnDelete(DeleteBehavior.Cascade);
            });
            ConfigureUserMovieOwnership(modelBuilder);
            ConfigureUserMovieWishlist(modelBuilder);
            ConfigureUserMovieReview(modelBuilder);
            ConfigureUserPersonReview(modelBuilder);
        }

        /// <inheritdoc />
        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            EnsureLegacyOwnersAreImmutable();
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }

        /// <inheritdoc />
        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            EnsureLegacyOwnersAreImmutable();
            return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        private void EnsureLegacyOwnersAreImmutable()
        {
            if (ChangeTracker.Entries<LegacyUserDataOwner>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
                throw new InvalidOperationException("旧所有者対応は更新・削除できません。");
        }

        private static void ConfigureMovieReviewScore(ModelBuilder modelBuilder)
        {
            // MovieReviewScore: 複合キー（MovieId + Provider）。提供元の追加時に主キーを作り直さずに済む
            modelBuilder.Entity<MovieReviewScore>()
                .HasKey(s => new { s.MovieId, s.Provider });

            // Provider: 既存の ExternalServiceId.Provider と同じく文字列で保存する
            modelBuilder.Entity<MovieReviewScore>()
                .Property(s => s.Provider)
                .HasConversion<string>();

            // Score: TMDB は 8.706 のような値を返すため小数第2位まで保持する
            modelBuilder.Entity<MovieReviewScore>()
                .Property(s => s.Score)
                .HasPrecision(4, 2);

            // MovieReviewScore と Movie の関連（映画削除時にスコアも削除）
            modelBuilder.Entity<MovieReviewScore>()
                .HasOne(s => s.Movie)
                .WithMany(m => m.ExternalReviewScores)
                .HasForeignKey(s => s.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            // 取り込み対象の抽出（提供元 + 最終取得日時）に使うインデックス
            modelBuilder.Entity<MovieReviewScore>()
                .HasIndex(s => new { s.Provider, s.FetchedAt });
        }

        private static void ConfigureMovieWatchProvider(ModelBuilder modelBuilder)
        {
            // MovieWatchProvider: 複合キー（MovieId + OfferType + TmdbProviderId）。
            // 同一サービスが複数の提供形態で提供する場合を別行として保持するため OfferType を含める
            modelBuilder.Entity<MovieWatchProvider>()
                .HasKey(p => new { p.MovieId, p.OfferType, p.TmdbProviderId });

            // OfferType: TMDB が新しいキーを返しても取り込めるよう列挙型にせず文字列で保存する
            modelBuilder.Entity<MovieWatchProvider>()
                .Property(p => p.OfferType)
                .HasMaxLength(32);

            modelBuilder.Entity<MovieWatchProvider>()
                .Property(p => p.ProviderName)
                .HasMaxLength(128);

            modelBuilder.Entity<MovieWatchProvider>()
                .Property(p => p.LogoPath)
                .HasMaxLength(256);

            // MovieWatchProvider と Movie の関連（映画削除時に配信情報も削除）
            modelBuilder.Entity<MovieWatchProvider>()
                .HasOne(p => p.Movie)
                .WithMany(m => m.WatchProviders)
                .HasForeignKey(p => p.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            // MovieWatchProviderState: 映画 1 件につき 1 行
            modelBuilder.Entity<MovieWatchProviderState>()
                .HasKey(s => s.MovieId);

            modelBuilder.Entity<MovieWatchProviderState>()
                .Property(s => s.WatchPageUrl)
                .HasMaxLength(512);

            modelBuilder.Entity<MovieWatchProviderState>()
                .HasOne(s => s.Movie)
                .WithOne(m => m.WatchProviderState)
                .HasForeignKey<MovieWatchProviderState>(s => s.MovieId)
                .OnDelete(DeleteBehavior.Cascade);

            // 取り込み対象の抽出と整列（最終試行日時の昇順）に使うインデックス
            modelBuilder.Entity<MovieWatchProviderState>()
                .HasIndex(s => s.AttemptedAt);
        }

        private static void ConfigureUserMovieOwnership(ModelBuilder modelBuilder)
        {
            // UserMovieOwnership: 複合キー（UserId + MovieId）
            modelBuilder.Entity<UserMovieOwnership>()
                .HasKey(u => new { u.UserId, u.MovieId });

            // UserMovieOwnership と Movie の関連
            modelBuilder.Entity<UserMovieOwnership>()
                .HasOne(u => u.Movie)
                .WithMany()
                .HasForeignKey(u => u.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        }

        private static void ConfigureUserMovieWishlist(ModelBuilder modelBuilder)
        {
            // UserMovieWishlist: 複合キー（UserId + MovieId）
            modelBuilder.Entity<UserMovieWishlist>()
                .HasKey(w => new { w.UserId, w.MovieId });

            // UserMovieWishlist と Movie の関連（映画削除時に Wishlist 項目も削除）
            modelBuilder.Entity<UserMovieWishlist>()
                .HasOne(w => w.Movie)
                .WithMany()
                .HasForeignKey(w => w.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        }

        private static void ConfigureUserMovieReview(ModelBuilder modelBuilder)
        {
            // UserMovieReview: 複合キー（UserId + MovieId）
            modelBuilder.Entity<UserMovieReview>()
                .HasKey(r => new { r.UserId, r.MovieId });

            // UserMovieReview.Rating: 必須（有効値は 1〜10）
            modelBuilder.Entity<UserMovieReview>()
                .Property(r => r.Rating)
                .IsRequired();

            // UserMovieReview と Movie の関連
            modelBuilder.Entity<UserMovieReview>()
                .HasOne(r => r.Movie)
                .WithMany()
                .HasForeignKey(r => r.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        }

        private static void ConfigureUserPersonReview(ModelBuilder modelBuilder)
        {
            // UserPersonReview: 複合キー（UserId + PersonId）
            modelBuilder.Entity<UserPersonReview>()
                .HasKey(r => new { r.UserId, r.PersonId });

            // UserPersonReview.Rating: 必須（有効値は 1〜10）
            modelBuilder.Entity<UserPersonReview>()
                .Property(r => r.Rating)
                .IsRequired();

            // UserPersonReview.InternalNote: 任意（最大 5000 文字）
            modelBuilder.Entity<UserPersonReview>()
                .Property(r => r.InternalNote)
                .HasMaxLength(5000);

            // UserPersonReview と Person の関連
            modelBuilder.Entity<UserPersonReview>()
                .HasOne(r => r.Person)
                .WithMany()
                .HasForeignKey(r => r.PersonId)
                .OnDelete(DeleteBehavior.Cascade);
        }
        private static List<CountryCode> ParseCountryCodes(string json)
        {
            var stringList = JsonSerializer.Deserialize<List<string>>(json, (JsonSerializerOptions?)null)
                             ?? new List<string>();
            var result = new List<CountryCode>();
            foreach (var s in stringList)
            {
                if (!string.IsNullOrWhiteSpace(s) && Enum.TryParse<CountryCode>(s, ignoreCase: true, out var code))
                {
                    result.Add(code);
                }
                // 不正な値は無視し、例外にはしない。
            }
            return result;
        }

        private static List<LanguageCode> ParseLanguageCodes(string json)
        {
            var stringList = JsonSerializer.Deserialize<List<string>>(json, (JsonSerializerOptions?)null)
                             ?? new List<string>();
            var result = new List<LanguageCode>();
            foreach (var s in stringList)
            {
                if (!string.IsNullOrWhiteSpace(s) && Enum.TryParse<LanguageCode>(s, ignoreCase: true, out var code))
                {
                    result.Add(code);
                }
                // 不正な値は無視し、例外にはしない。
            }
            return result;
        }
    }
}
