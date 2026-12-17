using CassaEventiAI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CassaEventiAI.Data;

public class CassaDbContext : DbContext
{
    private readonly string _dbPath;

    public CassaDbContext(string dbPath) { _dbPath = dbPath; }
    public CassaDbContext() { _dbPath = "cassa_default.db"; }

    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<OperatorShift> OperatorShifts => Set<OperatorShift>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ReceiptConfig> ReceiptConfigs => Set<ReceiptConfig>();

    protected override void OnConfiguring(DbContextOptionsBuilder o)
    {
        if (!o.IsConfigured)
            o.UseSqlite($"Data Source={_dbPath};Pooling=False");
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Sale>()
            .HasMany(s => s.Items).WithOne(i => i.Sale)
            .HasForeignKey(i => i.SaleId).OnDelete(DeleteBehavior.Cascade);

        m.Entity<Sale>().Property(s => s.Total).HasColumnType("decimal(10,2)");
        m.Entity<Sale>().Property(s => s.Subtotal).HasColumnType("decimal(10,2)");
        m.Entity<SaleItem>().Property(i => i.LineTotal).HasColumnType("decimal(10,2)");
        m.Entity<OperatorShift>().Property(s => s.TotalAmount).HasColumnType("decimal(10,2)");
    }

    public static CassaDbContext Create(string path, Func<(List<Department> Departments, List<Product> Products)>? loadLegacyCatalog = null,
        Func<ReceiptConfig>? loadLegacyReceiptConfig = null)
    {
        var ctx = new CassaDbContext(path);
        try
        {
            var existingDatabase = System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 0;
            ctx.Database.EnsureCreated();

            // EnsureCreated non aggiunge tabelle a un database creato da una versione precedente.
            using var transaction = ctx.Database.BeginTransaction();
            var connection = ctx.Database.GetDbConnection();
            using var command = connection.CreateCommand();
            command.Transaction = ctx.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Departments', 'Products')";
            var catalogTables = Convert.ToInt32(command.ExecuteScalar());
            if (catalogTables == 1)
                throw new InvalidOperationException("Schema catalogo incompleto nel database dell'evento.");
            if (catalogTables == 0)
            {
                ctx.Database.ExecuteSqlRaw("CREATE TABLE Departments (Id INTEGER NOT NULL CONSTRAINT PK_Departments PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Color TEXT NOT NULL, SortOrder INTEGER NOT NULL, IsActive INTEGER NOT NULL, PrintSeparateReceipt INTEGER NOT NULL)");
                ctx.Database.ExecuteSqlRaw("CREATE TABLE Products (Id INTEGER NOT NULL CONSTRAINT PK_Products PRIMARY KEY AUTOINCREMENT, DepartmentId INTEGER NOT NULL, Name TEXT NOT NULL, Price TEXT NOT NULL, IsActive INTEGER NOT NULL, TrackStock INTEGER NOT NULL, StockQty INTEGER NOT NULL, SortOrder INTEGER NOT NULL)");
                if (existingDatabase && loadLegacyCatalog != null)
                {
                    var (departments, products) = loadLegacyCatalog();
                    ctx.Departments.AddRange(departments);
                    ctx.Products.AddRange(products);
                    ctx.SaveChanges();
                    ctx.ChangeTracker.Clear();
                }
            }

            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'ReceiptConfigs'";
            var receiptTableExists = Convert.ToInt32(command.ExecuteScalar()) != 0;
            if (!receiptTableExists)
            {
                ctx.Database.ExecuteSqlRaw("CREATE TABLE ReceiptConfigs (Id INTEGER NOT NULL CONSTRAINT PK_ReceiptConfigs PRIMARY KEY, HeaderText TEXT NOT NULL, FooterText TEXT NOT NULL, ExtraFooterText TEXT NOT NULL, ExtraFooterEnabled INTEGER NOT NULL, ExtraFooterOnlyFirst INTEGER NOT NULL, PrintFiscalReceipt INTEGER NOT NULL, PrintOperator INTEGER NOT NULL, PrintPrices INTEGER NOT NULL, PrintDepartmentSubtotals INTEGER NOT NULL, CopiesCount INTEGER NOT NULL)");
            }
            if (!ctx.ReceiptConfigs.Any())
            {
                var receipt = existingDatabase && !receiptTableExists && loadLegacyReceiptConfig != null
                    ? loadLegacyReceiptConfig() : new ReceiptConfig();
                receipt.Id = 1;
                ctx.ReceiptConfigs.Add(receipt);
                ctx.SaveChanges();
                ctx.ChangeTracker.Clear();
            }
            transaction.Commit();
            return ctx;
        }
        catch
        {
            ctx.Dispose();
            throw;
        }
    }
}
