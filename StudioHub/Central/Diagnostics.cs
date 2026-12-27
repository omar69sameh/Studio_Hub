using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Briefcase.Central;

namespace StudioHub;

internal static class Diagnostics
{
    // Deliberately allowlist fields. Device labels, account names, alerts, raw messages
    // and activity history can contain private information and must never be copied here.
    internal static void Write(Stream target,Health health,long databaseBytes,bool shared=false)
    {
        using var zip=new ZipArchive(target,ZipArchiveMode.Create,true);
        void Add(string name,object data)
        {
            using var stream=zip.CreateEntry(name+".json").Open();
            JsonSerializer.Serialize(stream,data,new JsonSerializerOptions{WriteIndented=true});
        }
        Add("system",new { Desktop=typeof(Workspace).Assembly.GetName().Version,
            Runtime=Environment.Version, DatabaseBytes=databaseBytes,health.Started,health.Latest,health.History,health.LastBackup,health.PublishedVersion });
        Add("settings",new { Scope=shared?"Studio":"Local",SampleSeconds=15,WarningFreePercent=15,CriticalFreePercent=5,
            ResourceThresholdPercent=90,HighMinutes=5,ErrorRetentionDays=90 });
        Add("ai",new { Model="qwen3.5:4b",health.Ai });
        Add("incidents",health.Issues.Select(x=>new{x.Category,x.Area,x.At,x.Count,x.State}));
    }
}
