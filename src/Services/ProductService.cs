using CassaEventiAI.Data;
using CassaEventiAI.Models;
using Microsoft.EntityFrameworkCore;
using System.IO;
using System.Text.Json;

namespace CassaEventiAI.Services;

public class ProductService(EventService events)
{
    private static readonly object CatalogLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private CassaDbContext OpenCatalog()
    {
        // Il contesto separato evita di interferire con le vendite tracciate dal contesto dell'evento.
        _ = events.Db;
        return new CassaDbContext(App.CurrentSettings.ActiveDbPath);
    }

    public List<Product> GetProducts(bool activeOnly = true)
    {
        using var db = OpenCatalog();
        var query = db.Products.AsNoTracking();
        if (activeOnly) query = query.Where(p => p.IsActive);
        return query.OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToList();
    }

    public List<Department> GetDepartments(bool activeOnly = true)
    {
        using var db = OpenCatalog();
        var query = db.Departments.AsNoTracking();
        if (activeOnly) query = query.Where(d => d.IsActive);
        return query.OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToList();
    }

    public void SaveProduct(Product product)
    {
        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            var existing = db.Products.Find(product.Id);
            if (existing == null)
            {
                product.Id = 0;
                db.Products.Add(product);
            }
            else db.Entry(existing).CurrentValues.SetValues(product);
            db.SaveChanges();
        }
    }

    public void DeleteProduct(int id)
    {
        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            var product = db.Products.Find(id);
            if (product != null) { db.Products.Remove(product); db.SaveChanges(); }
        }
    }

    public void SaveDepartment(Department department)
    {
        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            var existing = db.Departments.Find(department.Id);
            if (existing == null)
            {
                department.Id = 0;
                db.Departments.Add(department);
            }
            else db.Entry(existing).CurrentValues.SetValues(department);
            db.SaveChanges();
        }
    }

    public void DeleteDepartment(int id)
    {
        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            var department = db.Departments.Find(id);
            if (department != null) { db.Departments.Remove(department); db.SaveChanges(); }
        }
    }

    public bool TryReserveStock(IEnumerable<(int ProductId, int Quantity)> items, out string? error)
    {
        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            var quantities = items.Where(x => x.Quantity > 0).GroupBy(x => x.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
            var products = db.Products.Where(p => quantities.Keys.Contains(p.Id)).ToList();
            foreach (var product in products.Where(p => p.TrackStock))
            {
                if (product.StockQty < quantities[product.Id])
                {
                    error = $"Stock insufficiente per '{product.Name}'. Disponibili: {product.StockQty}.";
                    return false;
                }
            }
            foreach (var product in products.Where(p => p.TrackStock))
                product.StockQty -= quantities[product.Id];
            db.SaveChanges();
            error = null;
            return true;
        }
    }

    public void RestoreStock(IEnumerable<(int ProductId, int Quantity)> items)
    {
        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            var quantities = items.Where(x => x.Quantity > 0).GroupBy(x => x.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
            var products = db.Products.Where(p => p.TrackStock && quantities.Keys.Contains(p.Id)).ToList();
            foreach (var product in products) product.StockQty += quantities[product.Id];
            db.SaveChanges();
        }
    }

    public bool CanAddToCart(int productId, int requestedQty)
    {
        var product = GetProductById(productId);
        return product == null || !product.TrackStock || requestedQty <= product.StockQty;
    }

    public string? GetDepartmentColor(int departmentId)
        => GetDepartments(false).FirstOrDefault(d => d.Id == departmentId)?.Color;

    public List<ProductGroup> GetProductGroupsByDepartment(bool activeOnly = true)
    {
        var departments = GetDepartments(activeOnly);
        var products = GetProducts(activeOnly);
        return departments.Select(d => new ProductGroup
        {
            DepartmentId = d.Id,
            DepartmentName = d.Name,
            DepartmentColor = string.IsNullOrWhiteSpace(d.Color) ? "#378ADD" : d.Color,
            Products = products.Where(p => p.DepartmentId == d.Id).OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToList()
        }).Where(g => g.Products.Count > 0).ToList();
    }

    public Product? GetProductById(int productId)
    {
        using var db = OpenCatalog();
        return db.Products.AsNoTracking().FirstOrDefault(p => p.Id == productId);
    }

    public Dictionary<int, Product> GetProductMap() => GetProducts(false).ToDictionary(p => p.Id);

    public bool DecrementStock(int productId, int qty)
        => qty <= 0 || TryReserveStock([(productId, qty)], out _);

    public void ExportCatalog(string path)
    {
        lock (CatalogLock)
        {
            var catalog = new CatalogTransfer { Departments = GetDepartments(false), Products = GetProducts(false) };
            File.WriteAllText(path, JsonSerializer.Serialize(catalog, JsonOptions));
        }
    }

    public void ImportCatalog(string path)
    {
        var catalog = JsonSerializer.Deserialize<CatalogTransfer>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Il file JSON non contiene un catalogo valido.");
        ImportCatalog(catalog);
    }

    public void ImportLegacyCatalog(string departmentsPath, string productsPath)
    {
        var catalog = new CatalogTransfer
        {
            Departments = JsonSerializer.Deserialize<List<Department>>(File.ReadAllText(departmentsPath), JsonOptions),
            Products = JsonSerializer.Deserialize<List<Product>>(File.ReadAllText(productsPath), JsonOptions)
        };
        ImportCatalog(catalog);
    }

    private void ImportCatalog(CatalogTransfer catalog)
    {
        if (catalog.Departments == null || catalog.Products == null)
            throw new InvalidDataException("Il file deve contenere gli elenchi Departments e Products.");
        if (catalog.Departments.Any(d => d == null || d.Id <= 0 || string.IsNullOrWhiteSpace(d.Name) || string.IsNullOrWhiteSpace(d.Color)) ||
            catalog.Departments.Select(d => d.Id).Distinct().Count() != catalog.Departments.Count)
            throw new InvalidDataException("I reparti devono avere ID positivi e univoci, nome e colore.");
        if (catalog.Products.Any(p => p == null || p.Id <= 0 || p.DepartmentId <= 0 || string.IsNullOrWhiteSpace(p.Name) || p.Price < 0) ||
            catalog.Products.Select(p => p.Id).Distinct().Count() != catalog.Products.Count)
            throw new InvalidDataException("Gli articoli devono avere ID positivi e univoci, nome, reparto e prezzo validi.");

        lock (CatalogLock)
        {
            using var db = OpenCatalog();
            using var transaction = db.Database.BeginTransaction();
            db.Products.ExecuteDelete();
            db.Departments.ExecuteDelete();
            db.Departments.AddRange(catalog.Departments);
            db.Products.AddRange(catalog.Products);
            db.SaveChanges();
            transaction.Commit();
        }
    }

    private sealed class CatalogTransfer
    {
        public List<Department>? Departments { get; set; }
        public List<Product>? Products { get; set; }
    }
}