using Microsoft.EntityFrameworkCore;
using TicketPro.Api.Models;

namespace TicketPro.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<PlatformStateRecord> PlatformStates => Set<PlatformStateRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<PlatformStateRecord>(entity =>
        {
            entity.ToTable("PlatformStates");
            entity.Property(x => x.PayloadJson).HasColumnType("text");
        });
    }
}
