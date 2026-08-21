using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public interface ISourceMiniChatService
    {
        Task<List<ChatMessageModel>> GetMessagesForSourceAsync(string sourceId);
        Task AddMessageAsync(string sourceId, ChatMessageModel message);
        Task ClearMessagesAsync(string sourceId);
    }

    public class SourceMiniChatService : ISourceMiniChatService
    {
        private readonly ILogger<SourceMiniChatService> _logger;
        private readonly string _storageDir;
        private readonly object _lockObj = new();

        public SourceMiniChatService(ILogger<SourceMiniChatService> logger)
        {
            _logger = logger;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _storageDir = Path.Combine(appData, "MyResearchAssistant", "source_minichats");
            Directory.CreateDirectory(_storageDir);
        }

        private string GetFilePathForSource(string sourceId)
        {
            var cleanId = string.Join("_", sourceId.Split(Path.GetInvalidFileNameChars()));
            return Path.Combine(_storageDir, $"{cleanId}.json");
        }

        public Task<List<ChatMessageModel>> GetMessagesForSourceAsync(string sourceId)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) return Task.FromResult(new List<ChatMessageModel>());

            lock (_lockObj)
            {
                try
                {
                    var filePath = GetFilePathForSource(sourceId);
                    if (File.Exists(filePath))
                    {
                        var json = File.ReadAllText(filePath);
                        var msgs = JsonSerializer.Deserialize<List<ChatMessageModel>>(json);
                        return Task.FromResult(msgs ?? new List<ChatMessageModel>());
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load mini-chat for source {SourceId}", sourceId);
                }
            }

            return Task.FromResult(new List<ChatMessageModel>());
        }

        public async Task AddMessageAsync(string sourceId, ChatMessageModel message)
        {
            if (string.IsNullOrWhiteSpace(sourceId) || message == null) return;

            var msgs = await GetMessagesForSourceAsync(sourceId);
            msgs.Add(message);

            lock (_lockObj)
            {
                try
                {
                    var filePath = GetFilePathForSource(sourceId);
                    var json = JsonSerializer.Serialize(msgs, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(filePath, json);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to save mini-chat message for source {SourceId}", sourceId);
                }
            }
        }

        public Task ClearMessagesAsync(string sourceId)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) return Task.CompletedTask;

            lock (_lockObj)
            {
                try
                {
                    var filePath = GetFilePathForSource(sourceId);
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to clear mini-chat for source {SourceId}", sourceId);
                }
            }

            return Task.CompletedTask;
        }
    }
}
