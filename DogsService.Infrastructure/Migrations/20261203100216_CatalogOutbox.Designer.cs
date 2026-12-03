using System;
using DogsService.Infrastructure.DbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

#nullable disable

namespace DogsService.Infrastructure.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261203100216_CatalogOutbox")]
    partial class CatalogOutbox
    {
        protected override void BuildTargetModel(ModelBuilder modelBuilder)
        {
#pragma warning disable 612, 618
            modelBuilder
                .HasAnnotation("ProductVersion", "9.0.1")
                .HasAnnotation("Relational:MaxIdentifierLength", 128);

            SqlServerModelBuilderExtensions.UseIdentityColumns(modelBuilder);

            modelBuilder.Entity("DogsService.Domain.Entities.BreedEntity", b =>
                {
                    b.Property<Guid>("Id")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("uniqueidentifier");

                    b.Property<string>("Description")
                        .HasMaxLength(500)
                        .HasColumnType("nvarchar(500)");

                    b.Property<string>("Name")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.HasKey("Id");

                    b.HasIndex("Name")
                        .IsUnique();

                    b.ToTable("Breeds", (string)null);

                    b.HasData(
                        new
                        {
                            Id = new Guid("11111111-1111-1111-1111-111111111111"),
                            Description = "Friendly and intelligent dog breed.",
                            Name = "Labrador Retriever"
                        },
                        new
                        {
                            Id = new Guid("22222222-2222-2222-2222-222222222222"),
                            Description = "Intelligent and versatile working dog breed.",
                            Name = "German Shepherd"
                        },
                        new
                        {
                            Id = new Guid("33333333-3333-3333-3333-333333333333"),
                            Description = "Friendly and curious hunting dog breed.",
                            Name = "Beagle"
                        },
                        new
                        {
                            Id = new Guid("44444444-4444-4444-4444-444444444444"),
                            Description = "Dog with mixed ancestry.",
                            Name = "Mixed Breed"
                        });
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogEntity", b =>
                {
                    b.Property<Guid>("Id")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("uniqueidentifier");

                    b.Property<Guid>("BreedId")
                        .HasColumnType("uniqueidentifier");

                    b.Property<string>("Color")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.Property<DateTime>("CreatedAt")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("datetime2")
                        .HasDefaultValueSql("SYSUTCDATETIME()");

                    b.Property<string>("CreatedBy")
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.Property<DateTime?>("DeletedAt")
                        .HasColumnType("datetime2");

                    b.Property<bool>("IsDeleted")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("bit")
                        .HasDefaultValue(false);

                    b.Property<Guid?>("KennelId")
                        .HasColumnType("uniqueidentifier");

                    b.Property<string>("Name")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.Property<byte[]>("RowVersion")
                        .IsConcurrencyToken()
                        .IsRequired()
                        .ValueGeneratedOnAddOrUpdate()
                        .HasColumnType("rowversion");

                    b.Property<string>("Status")
                        .IsRequired()
                        .ValueGeneratedOnAdd()
                        .HasMaxLength(30)
                        .HasColumnType("nvarchar(30)")
                        .HasDefaultValue("Available");

                    b.Property<int>("TailLength")
                        .HasColumnType("int");

                    b.Property<DateTime?>("UpdatedAt")
                        .HasColumnType("datetime2");

                    b.Property<string>("UpdatedBy")
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.Property<decimal>("Weight")
                        .HasPrecision(6, 2)
                        .HasColumnType("decimal(6,2)");

                    b.HasKey("Id");

                    b.HasIndex("KennelId")
                        .HasDatabaseName("IX_Dogs_KennelId_Active")
                        .HasFilter("[IsDeleted] = 0");

                    b.HasIndex("Name")
                        .IsUnique()
                        .HasDatabaseName("IX_Dogs_Name_Active")
                        .HasFilter("[IsDeleted] = 0");

                    b.HasIndex("Status")
                        .HasDatabaseName("IX_Dogs_Status_Active")
                        .HasFilter("[IsDeleted] = 0");

                    b.HasIndex("BreedId", "Status")
                        .HasDatabaseName("IX_Dogs_BreedId_Status_Active")
                        .HasFilter("[IsDeleted] = 0");

                    b.ToTable("Dogs", null, t =>
                        {
                            t.HasCheckConstraint("CK_Dogs_Status", "[Status] IN ('Available', 'Reserved', 'Adopted', 'UnderTreatment')");

                            t.HasCheckConstraint("CK_Dogs_TailLength", "[TailLength] >= 0");

                            t.HasCheckConstraint("CK_Dogs_Weight", "[Weight] > 0");
                        });
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogFeatureEntity", b =>
                {
                    b.Property<Guid>("DogId")
                        .HasColumnType("uniqueidentifier");

                    b.Property<Guid>("FeatureId")
                        .HasColumnType("uniqueidentifier");

                    b.Property<DateTime>("AssignedAt")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("datetime2")
                        .HasDefaultValueSql("SYSUTCDATETIME()");

                    b.Property<string>("Notes")
                        .HasMaxLength(500)
                        .HasColumnType("nvarchar(500)");

                    b.HasKey("DogId", "FeatureId");

                    b.HasIndex("FeatureId", "AssignedAt");

                    b.ToTable("DogFeatures", (string)null);
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogProfileEntity", b =>
                {
                    b.Property<Guid>("DogId")
                        .HasColumnType("uniqueidentifier");

                    b.Property<DateTime?>("BirthDate")
                        .HasColumnType("datetime2");

                    b.Property<string>("Description")
                        .HasMaxLength(1000)
                        .HasColumnType("nvarchar(1000)");

                    b.Property<string>("Gender")
                        .HasMaxLength(20)
                        .HasColumnType("nvarchar(20)");

                    b.Property<string>("Temperament")
                        .HasMaxLength(500)
                        .HasColumnType("nvarchar(500)");

                    b.HasKey("DogId");

                    b.ToTable("DogProfiles", null, t =>
                        {
                            t.HasCheckConstraint("CK_DogProfiles_Gender", "[Gender] IS NULL OR [Gender] IN ('Male', 'Female', 'Unknown')");
                        });
                });

            modelBuilder.Entity("DogsService.Domain.Entities.FeatureEntity", b =>
                {
                    b.Property<Guid>("Id")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("uniqueidentifier");

                    b.Property<string>("Description")
                        .HasMaxLength(500)
                        .HasColumnType("nvarchar(500)");

                    b.Property<string>("Name")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.HasKey("Id");

                    b.HasIndex("Name")
                        .IsUnique();

                    b.ToTable("Features", (string)null);

                    b.HasData(
                        new
                        {
                            Id = new Guid("dddddddd-dddd-dddd-dddd-dddddddddddd"),
                            Description = "Friendly towards people and other animals.",
                            Name = "Friendly"
                        },
                        new
                        {
                            Id = new Guid("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"),
                            Description = "Has completed basic obedience training.",
                            Name = "Trained"
                        },
                        new
                        {
                            Id = new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                            Description = "Comfortable interacting with children.",
                            Name = "Good with children"
                        },
                        new
                        {
                            Id = new Guid("12345678-1234-1234-1234-123456789012"),
                            Description = "Has a high activity level and enjoys exercise.",
                            Name = "Active"
                        });
                });

            modelBuilder.Entity("DogsService.Domain.Entities.KennelEntity", b =>
                {
                    b.Property<Guid>("Id")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("uniqueidentifier");

                    b.Property<int>("Capacity")
                        .HasColumnType("int");

                    b.Property<string>("Location")
                        .IsRequired()
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.Property<string>("Name")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.HasKey("Id");

                    b.HasIndex("Name")
                        .IsUnique();

                    b.ToTable("Kennels", null, t =>
                        {
                            t.HasCheckConstraint("CK_Kennels_Capacity", "[Capacity] > 0");
                        });

                    b.HasData(
                        new
                        {
                            Id = new Guid("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                            Capacity = 10,
                            Location = "Shelter Building 1",
                            Name = "Kennel A"
                        },
                        new
                        {
                            Id = new Guid("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
                            Capacity = 15,
                            Location = "Shelter Building 2",
                            Name = "Kennel B"
                        },
                        new
                        {
                            Id = new Guid("cccccccc-cccc-cccc-cccc-cccccccccccc"),
                            Capacity = 8,
                            Location = "Shelter Building 3",
                            Name = "Kennel C"
                        });
                });

            modelBuilder.Entity("DogsService.Infrastructure.DbContext.CatalogOutboxMessage", b =>
                {
                    b.Property<long>("Id")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("bigint");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<long>("Id"));

                    b.Property<Guid>("EventId")
                        .HasColumnType("uniqueidentifier");

                    b.Property<string>("EventType")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.Property<string>("Payload")
                        .IsRequired()
                        .HasColumnType("nvarchar(max)");

                    b.Property<string>("TraceParent")
                        .HasColumnType("nvarchar(max)");

                    b.Property<string>("TraceState")
                        .HasColumnType("nvarchar(max)");

                    b.HasKey("Id");

                    b.HasIndex("EventId")
                        .IsUnique();

                    b.ToTable("CatalogOutbox", (string)null);
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogEntity", b =>
                {
                    b.HasOne("DogsService.Domain.Entities.BreedEntity", "Breed")
                        .WithMany("Dogs")
                        .HasForeignKey("BreedId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("DogsService.Domain.Entities.KennelEntity", "Kennel")
                        .WithMany("Dogs")
                        .HasForeignKey("KennelId")
                        .OnDelete(DeleteBehavior.SetNull);

                    b.Navigation("Breed");

                    b.Navigation("Kennel");
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogFeatureEntity", b =>
                {
                    b.HasOne("DogsService.Domain.Entities.DogEntity", "Dog")
                        .WithMany("DogFeatures")
                        .HasForeignKey("DogId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.HasOne("DogsService.Domain.Entities.FeatureEntity", "Feature")
                        .WithMany("DogFeatures")
                        .HasForeignKey("FeatureId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("Dog");

                    b.Navigation("Feature");
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogProfileEntity", b =>
                {
                    b.HasOne("DogsService.Domain.Entities.DogEntity", "Dog")
                        .WithOne("Profile")
                        .HasForeignKey("DogsService.Domain.Entities.DogProfileEntity", "DogId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Dog");
                });

            modelBuilder.Entity("DogsService.Domain.Entities.BreedEntity", b =>
                {
                    b.Navigation("Dogs");
                });

            modelBuilder.Entity("DogsService.Domain.Entities.DogEntity", b =>
                {
                    b.Navigation("DogFeatures");

                    b.Navigation("Profile");
                });

            modelBuilder.Entity("DogsService.Domain.Entities.FeatureEntity", b =>
                {
                    b.Navigation("DogFeatures");
                });

            modelBuilder.Entity("DogsService.Domain.Entities.KennelEntity", b =>
                {
                    b.Navigation("Dogs");
                });
#pragma warning restore 612, 618
        }
    }
}
