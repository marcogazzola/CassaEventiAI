using CassaEventiAI.Data;
using CassaEventiAI.Models;
using Microsoft.EntityFrameworkCore;
using System.IO;
using System.Text.Json;

namespace CassaEventiAI.Services;

public class ReceiptConfigService(EventService events)
{
    private CassaDbContext OpenDatabase()
    {
        _ = events.Db;
        return new CassaDbContext(App.CurrentSettings.ActiveDbPath);
    }

    public ReceiptConfig Load()
    {
        using var db = OpenDatabase();
        return db.ReceiptConfigs.AsNoTracking().SingleOrDefault(c => c.Id == 1)
            ?? throw new InvalidOperationException("Configurazione scontrino non trovata nel database dell'evento.");
    }

    public void Save(ReceiptConfig config)
    {
        using var db = OpenDatabase();
        var existing = db.ReceiptConfigs.SingleOrDefault(c => c.Id == 1);
        config.Id = 1;
        if (existing == null) db.ReceiptConfigs.Add(config);
        else db.Entry(existing).CurrentValues.SetValues(config);
        db.SaveChanges();
    }

    public void ExportJson(string path)
        => File.WriteAllText(path, JsonSerializer.Serialize(Load(), new JsonSerializerOptions { WriteIndented = true }));

    public void ImportJson(string path)
    {
        var config = JsonSerializer.Deserialize<ReceiptConfig>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Configurazione scontrino JSON non valida.");
        if (config.HeaderText == null || config.FooterText == null || config.ExtraFooterText == null || config.CopiesCount < 1)
            throw new InvalidDataException("Configurazione scontrino JSON non valida.");
        Save(config);
    }
}