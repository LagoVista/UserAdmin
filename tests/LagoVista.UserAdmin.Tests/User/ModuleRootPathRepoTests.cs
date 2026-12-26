using LagoVista.CloudStorage.Interfaces;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Models.Security;
using LagoVista.UserAdmin.Repos.Repos.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Tests.User
{
    [TestClass]
    public class ModuleRootPathRepoTests
    {
        private readonly Dictionary<string, string> _cache = new Dictionary<string, string>();
        private readonly Dictionary<string, Module> _documents = new Dictionary<string, Module>();
        private readonly Mock<IDocumentStorageClient> _storage = new Mock<IDocumentStorageClient>();
        private ModuleRepo _repo;

        [TestInitialize]
        public void Initialize()
        {
            var cache = new Mock<ICacheProvider>();
            cache.Setup(c => c.GetAsync(It.IsAny<string>()))
                .ReturnsAsync((string key) => _cache.TryGetValue(key, out var value) ? value : null);
            cache.Setup(c => c.AddAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan?>()))
                .Callback((string key, string value, TimeSpan? ttl) => _cache[key] = value)
                .Returns(Task.CompletedTask);
            cache.Setup(c => c.RemoveAsync(It.IsAny<string>()))
                .Callback((string key) => _cache.Remove(key)).Returns(Task.CompletedTask);

            _storage.SetupGet(s => s.DatabaseName).Returns("test");
            _storage.Setup(s => s.QueryAsync(It.IsAny<Expression<Func<Module, bool>>>()))
                .ReturnsAsync((Expression<Func<Module, bool>> query) =>
                    _documents.Values.Where(query.Compile()).Select(Clone).ToList().AsEnumerable());
            _storage.Setup(s => s.GetDocumentAsync<Module>(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
                .ReturnsAsync((string id, string partition, bool required) => _documents.TryGetValue(id, out var module) ? Clone(module) : null);
            _storage.Setup(s => s.UpsertDocumentAsync(It.IsAny<Module>(), It.IsAny<string>()))
                .Callback((Module module, string etag) => _documents[module.Id] = Clone(module))
                .ReturnsAsync(() => null);
            _storage.Setup(s => s.CreateDocumentAsync(It.IsAny<Module>()))
                .Callback((Module module) => _documents.Add(module.Id, Clone(module)))
                .ReturnsAsync(() => null);
            var provider = new Mock<IDocumentStorageClientProvider>();
            provider.Setup(p => p.GetClient()).Returns(_storage.Object);
            var services = new Mock<IDocumentCloudCachedServices>();
            services.SetupGet(s => s.DocumentStorageClientProvider).Returns(provider.Object);
            services.SetupGet(s => s.CacheProvider).Returns(cache.Object);
            services.SetupGet(s => s.AdminLogger).Returns(new Mock<IAdminLogger>().Object);
            _repo = new ModuleRepo(services.Object);
        }

        [TestMethod]
        public async Task RootPath_Uses_Separate_Cache_And_Does_Not_Cache_Misses()
        {
            var module = NewModule("ai-customer-module", "ai");
            module.IsDeleted = null;
            _documents.Add(module.Id, module);
            Assert.IsNull(await _repo.GetModuleByRootPathAsync("AI"));
            Assert.IsNull(await _repo.GetModuleByRootPathAsync("missing"));
            Assert.AreEqual(module.Id, (await _repo.GetModuleByRootPathAsync("ai")).Id);
            Assert.AreEqual(module.Id, (await _repo.GetModuleByRootPathAsync("ai")).Id);
            _storage.Verify(s => s.QueryAsync(It.IsAny<Expression<Func<Module, bool>>>()), Times.Exactly(3));
            Assert.IsTrue(_cache.ContainsKey(RootCacheKey("ai")));
            Assert.IsFalse(_cache.ContainsKey(RootCacheKey("missing")));
            Assert.IsFalse(_cache.ContainsKey($"{ModuleRepo.MODULE_CACHE_KEY}_ai"));
        }

        [TestMethod]
        public async Task RootPath_Cache_Is_Invalidated_On_Rename_And_Delete()
        {
            var original = NewModule("module-key", "old-path");
            _documents.Add(original.Id, original);
            Assert.IsNotNull(await _repo.GetModuleByRootPathAsync("old-path"));
            _cache[RootCacheKey("new-path")] = JsonConvert.SerializeObject(original);

            var updated = Clone(original);
            updated.RootPath = "new-path";
            await _repo.UpdateModuleAsync(updated);
            Assert.IsFalse(_cache.ContainsKey(RootCacheKey("old-path")));
            Assert.IsFalse(_cache.ContainsKey(RootCacheKey("new-path")));
            Assert.IsNull(await _repo.GetModuleByRootPathAsync("old-path"));
            Assert.AreEqual("new-path", (await _repo.GetModuleByRootPathAsync("new-path")).RootPath);

            await _repo.DeleteModuleAsync(updated.Id);
            Assert.IsFalse(_cache.ContainsKey(RootCacheKey("new-path")));
            Assert.IsNull(await _repo.GetModuleByRootPathAsync("new-path"));
        }

        [TestMethod]
        public async Task RootPath_Query_Excludes_Deleted_And_Does_Not_Match_Null()
        {
            var deleted = NewModule("deleted-module", "ai");
            deleted.IsDeleted = true;
            _documents.Add(deleted.Id, deleted);
            var legacy = NewModule("legacy-module", null);
            _documents.Add(legacy.Id, legacy);
            Assert.IsNull(await _repo.GetModuleByRootPathAsync("ai"));
            Assert.IsNull(await _repo.GetModuleByRootPathAsync(null));
            Assert.IsNull(await _repo.GetModuleByRootPathAsync("legacy-module"));
        }

        private static string RootCacheKey(string path) => $"{ModuleRepo.MODULE_ROOT_PATH_CACHE_KEY}_{path}";
        private static Module Clone(Module module) => JsonConvert.DeserializeObject<Module>(JsonConvert.SerializeObject(module));

        private static Module NewModule(string key, string path)
        {
            var org = EntityHeader.Create("C8AD4589F26842E7A1AEFBAEFC979C9B", "Test Organization");
            var user = EntityHeader.Create("A1234567890B1234567890C123456789", "Test User");
            return new Module
            {
                Id = Guid.NewGuid().ToString("N").ToUpperInvariant(),
                Key = key, Name = key, RootPath = path, EntityType = nameof(Module),
                OwnerOrganization = org, CreatedBy = user, LastUpdatedBy = user,
                CardTitle = key, CardSummary = "Test module summary", IsDeleted = false, IsDraft = true
            };
        }
    }
}
