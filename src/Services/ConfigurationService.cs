using System;
using System.IO;
using AutoPalace.Models;
using Newtonsoft.Json;

namespace AutoPalace.Services;

/// <summary>Loads and saves config.json in the plugin's config folder.</summary>
public sealed class ConfigurationService : IDisposable
{
    private readonly string configFilePath;
    private Configuration? configuration;

    /// <summary>
    /// True when no configuration file existed on disk, i.e. this is a first install.
    /// Used to keep the release notes from greeting brand-new users.
    /// </summary>
    public bool IsNewConfiguration { get; private set; }

    public Configuration Configuration => configuration ??= LoadConfiguration();

    public ConfigurationService()
    {
        var configDirectory = Plugin.PluginInterface.ConfigDirectory.FullName;
        configFilePath = Path.Combine(configDirectory, "config.json");
        Directory.CreateDirectory(configDirectory);
    }

    public void Save()
    {
        try
        {
            var json = JsonConvert.SerializeObject(Configuration, Formatting.Indented);
            File.WriteAllText(configFilePath, json);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to save configuration to {ConfigPath}", configFilePath);
        }
    }

    private Configuration LoadConfiguration()
    {
        try
        {
            // A hand-fixed config dropped next to it: the unloading plugin saves over config.json, so a
            // correction made from outside goes here and takes its place on the next load.
            var pending = Path.ChangeExtension(configFilePath, ".pending.json");
            if (File.Exists(pending))
            {
                File.Copy(pending, configFilePath, overwrite: true);
                File.Delete(pending);
                Plugin.Log.Info("Configuration replaced from {Pending}", pending);
            }

            if (File.Exists(configFilePath))
            {
                var json = File.ReadAllText(configFilePath);
                // Replace, not merge: otherwise list defaults would be doubled up with the saved ones.
                var config = JsonConvert.DeserializeObject<Configuration>(json, new JsonSerializerSettings
                {
                    ObjectCreationHandling = ObjectCreationHandling.Replace,
                });
                if (config != null)
                {
                    config.Sanitize();
                    Plugin.Log.Debug("Configuration loaded from {ConfigPath}", configFilePath);
                    return config;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Failed to load configuration from {ConfigPath}", configFilePath);
        }

        Plugin.Log.Info("Creating new configuration");
        IsNewConfiguration = true;
        var fresh = new Configuration();
        fresh.Sanitize();
        return fresh;
    }

    public void Dispose()
    {
        Save();
    }
}
