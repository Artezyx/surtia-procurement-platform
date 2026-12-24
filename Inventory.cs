using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

public class Item {
    public int Id {get;set;}
    public required string Sku {get;set;}
    public required string Name {get;set;}
    public int Stock {get;set;}
    public int Daily {get;set;}
    public int Days {get;set;}
    public int Buffer {get;set;}
    public int Pack {get;set;}
    [ConcurrencyCheck] public int Revision {get;set;}
    [NotMapped] public int Minimum => Daily*Days+Buffer;
    [NotMapped] public int Suggested => Stock >= Minimum ? 0 :
        (Minimum+Daily*7-Stock+Pack-1)/Pack*Pack;
}
public enum Stage { Pendiente, Aprobada, Rechazada, Enviada, Recibida }
public class Purchase {
    public int Id {get;set;}
    public Guid Reference {get;set;}=Guid.NewGuid();
    public int ItemId {get;set;}
    public Item Item {get;set;}=null!;
    public int Units {get;set;}
    public int Initial {get;set;}
    public required string Reason {get;set;}
    [ConcurrencyCheck] public Stage Status {get;set;}
    public string? Note {get;set;}
}
public class Store(DbContextOptions<Store> options):DbContext(options) {
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Purchase> Orders => Set<Purchase>();
    public DbSet<Audit> Events => Set<Audit>();
    protected override void OnModelCreating(ModelBuilder b) {
        b.Entity<Item>().HasIndex(x=>x.Sku).IsUnique();
        b.Entity<Purchase>().HasIndex(x=>x.Reference).IsUnique();
    }
    public async Task Seed() {
        if (await Items.AnyAsync()) return;
        Items.AddRange(
            new Item{Sku="PEL-045",Name="Película protectora",Stock=46,Daily=12,Days=5,Buffer=20,Pack=10},
            new Item{Sku="ETQ-120",Name="Etiqueta de lote",Stock=350,Daily=80,Days=4,Buffer=100,Pack=50},
            new Item{Sku="NUC-076",Name="Núcleo de cartón",Stock=220,Daily=15,Days=6,Buffer=40,Pack=20},
            new Item{Sku="CIN-080",Name="Cinta de empaque",Stock=64,Daily=8,Days=3,Buffer=10,Pack=12});
        await SaveChangesAsync();
    }
}
public record Board(List<Item> Items,List<Purchase> Orders) {
    public bool Busy(int id) => Orders.Any(o=>o.ItemId==id && o.Status is not (Stage.Rechazada or Stage.Recibida));
}
