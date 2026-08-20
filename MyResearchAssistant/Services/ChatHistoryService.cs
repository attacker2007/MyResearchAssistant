using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MyResearchAssistant.Models;

namespace MyResearchAssistant.Services
{
    public class ChatHistoryData
    {
        public List<ChatSession> Sessions { get; set; } = new();
        public List<ChatMessageModel> Messages { get; set; } = new();
    }

    public class ChatHistoryService : IChatHistoryService
    {
        private readonly ILogger<ChatHistoryService> _logger;
        private readonly string _storageFilePath;
        private readonly ChatHistoryData _data = new();
        private readonly object _lockObj = new();

        public ChatHistoryService(ILogger<ChatHistoryService> logger)
        {
            _logger = logger;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var folder = Path.Combine(appData, "MyResearchAssistant");
            Directory.CreateDirectory(folder);
            _storageFilePath = Path.Combine(folder, "chat_history.json");

            LoadFromFile();
        }

        private void LoadFromFile()
        {
            try
            {
                if (File.Exists(_storageFilePath))
                {
                    var json = File.ReadAllText(_storageFilePath);
                    var data = JsonSerializer.Deserialize<ChatHistoryData>(json);
                    if (data != null)
                    {
                        _data.Sessions = data.Sessions ?? new();
                        _data.Messages = data.Messages ?? new();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load chat history from file.");
            }
        }

        private void SaveToFile()
        {
            try
            {
                var json = JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_storageFilePath, json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to save chat history to file.");
            }
        }

        public Task<List<ChatSession>> GetSessionsAsync()
        {
            lock (_lockObj)
            {
                if (_data.Sessions.Count == 0)
                {
                    var defaultSession = new ChatSession
                    {
                        Id = Guid.NewGuid().ToString(),
                        Title = "Default Research Chat",
                        CreatedAt = DateTime.Now,
                        UpdatedAt = DateTime.Now
                    };
                    _data.Sessions.Add(defaultSession);
                    SaveToFile();
                }

                return Task.FromResult(_data.Sessions.OrderByDescending(s => s.UpdatedAt).ToList());
            }
        }

        public Task<ChatSession> CreateSessionAsync(string? title = null)
        {
            lock (_lockObj)
            {
                var session = new ChatSession
                {
                    Id = Guid.NewGuid().ToString(),
                    Title = !string.IsNullOrWhiteSpace(title) ? title : $"Chat {DateTime.Now:yyyy-MM-dd HH:mm}",
                    CreatedAt = DateTime.Now,
                    UpdatedAt = DateTime.Now
                };

                _data.Sessions.Add(session);
                SaveToFile();

                return Task.FromResult(session);
            }
        }

        public Task<List<ChatMessageModel>> GetMessagesAsync(string sessionId)
        {
            lock (_lockObj)
            {
                var msgs = _data.Messages
                    .Where(m => m.SessionId == sessionId)
                    .OrderBy(m => m.Timestamp)
                    .ToList();
                return Task.FromResult(msgs);
            }
        }

        public Task AddMessageAsync(ChatMessageModel message)
        {
            lock (_lockObj)
            {
                _data.Messages.Add(message);

                var session = _data.Sessions.FirstOrDefault(s => s.Id == message.SessionId);
                if (session != null)
                {
                    session.UpdatedAt = DateTime.Now;
                    if (session.Title == "New Research Chat" || session.Title.StartsWith("Default Research Chat"))
                    {
                        if (message.Role == "You" && !string.IsNullOrWhiteSpace(message.Content))
                        {
                            session.Title = message.Content.Length > 30 ? message.Content.Substring(0, 30) + "..." : message.Content;
                        }
                    }
                }

                SaveToFile();
            }

            return Task.CompletedTask;
        }

        public Task DeleteSessionAsync(string sessionId)
        {
            lock (_lockObj)
            {
                _data.Sessions.RemoveAll(s => s.Id == sessionId);
                _data.Messages.RemoveAll(m => m.SessionId == sessionId);
                SaveToFile();
            }

            return Task.CompletedTask;
        }

        public Task UpdateSessionTitleAsync(string sessionId, string newTitle)
        {
            lock (_lockObj)
            {
                var session = _data.Sessions.FirstOrDefault(s => s.Id == sessionId);
                if (session != null)
                {
                    session.Title = newTitle;
                    session.UpdatedAt = DateTime.Now;
                    SaveToFile();
                }
            }
            return Task.CompletedTask;
        }
    }
}
