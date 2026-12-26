// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 873b7298fab2197454ffc9c44d6af2043c569c08d6749bc656db659a05f1f974
// IndexVersion: 2
// --- END CODE INDEX META ---
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Tests.User
{
    [TestClass]
    public class ModuleAccessTests : SecurityBase
    {
        [TestMethod]
        public async Task Should_Resolve_Root_Path_And_Preserve_Role_Access()
        {
            _mod1.RootPath = "ai";
            AddModuleAccess(_role1, _mod1);
            var module = await AccessManager.GetUserModuleAsync("ai", USER_ID, ORG_ID);
            Assert.AreEqual(_mod1.Id, module.Id);
            Assert.AreEqual(_mod1.Key, module.Key);
            Assert.AreEqual(1, module.UserAccess.Read.Value);
            var legacy = await AccessManager.GetUserModuleAsync(_mod1.Key, USER_ID, ORG_ID);
            Assert.AreEqual(module.Id, legacy.Id);
            Assert.AreEqual(module.UserAccess.Read.Value, legacy.UserAccess.Read.Value);
        }

        [TestMethod]
        public async Task Should_Prefer_Root_Path_Over_Another_Modules_Key()
        {
            _mod1.RootPath = _mod5.Key;
            var module = await AccessManager.GetUserModuleAsync(_mod5.Key, USER_ID, ORG_ID);
            Assert.AreEqual(_mod1.Id, module.Id);
            var tree = await AccessManager.GetFullAppTreeForUserAsync(USER_ID, ORG_ID);
            Assert.IsTrue(tree.Exists(mod => mod.Id == _mod5.Id));
            Assert.IsFalse(tree.Exists(mod => mod.Id == _mod1.Id));
        }

        [TestMethod]
        public async Task Should_Fall_Back_To_Key_For_Missing_Root_Path()
        {
            _mod1.RootPath = null;
            var module = await AccessManager.GetUserModuleAsync(_mod1.Key, USER_ID, ORG_ID);
            Assert.AreEqual(_mod1.Id, module.Id);
            Assert.AreEqual(_mod1.Key.ToString(), module.RootPath);
        }

        [TestMethod]
        public async Task Should_Exclude_Deleted_Root_Path_And_Keep_Key_Fallback()
        {
            _mod1.RootPath = _mod5.Key;
            _mod1.IsDeleted = true;
            var module = await AccessManager.GetUserModuleAsync(_mod5.Key, USER_ID, ORG_ID);
            Assert.AreEqual(_mod5.Id, module.Id);
        }

        [TestMethod]
        public async Task Should_Preserve_Invalid_Module_Error()
        {
            var error = await Assert.ThrowsExceptionAsync<System.ArgumentException>(
                () => AccessManager.GetUserModuleAsync("missing-module", USER_ID, ORG_ID));
            Assert.AreEqual("Invalid Module: missing-module", error.Message);
        }

        [TestMethod]
        public async Task Should_Get_Non_Restricted_Module()
        {
            _mod5.RestrictByDefault = false;
            
            var modules = await AccessManager.GetUserModulesAsync(USER_ID, ORG_ID);

            AssertContainsModule(modules, _mod5);
            AssertDoesNotContainsModule(modules, _mod1);
            AssertDoesNotContainsModule(modules, _mod2);
            AssertDoesNotContainsModule(modules, _mod3);
            AssertDoesNotContainsModule(modules, _mod4);
        }

        [TestMethod]
        public async Task Should_Get_Role_Added_Module()
        {
            _mod5.RestrictByDefault = false;
          
            AddModuleAccess(_role1, _mod1);

            var modules = await AccessManager.GetUserModulesAsync(USER_ID, ORG_ID);
            AssertContainsModule(modules, _mod5);
            AssertContainsModule(modules, _mod1);
            AssertDoesNotContainsModule(modules, _mod2);
            AssertDoesNotContainsModule(modules, _mod3);
            AssertDoesNotContainsModule(modules, _mod4);
        }

        [TestMethod]
        public async Task Should_Remove_Non_Restricted_When_Disabled()
        {
            _mod5.RestrictByDefault = false;
            
            AddModuleAccess(_role1, _mod5, -1);

            var modules = await AccessManager.GetUserModulesAsync(USER_ID, ORG_ID);
            AssertDoesNotContainsModule(modules, _mod1);
            AssertDoesNotContainsModule(modules, _mod2);
            AssertDoesNotContainsModule(modules, _mod3);
            AssertDoesNotContainsModule(modules, _mod4);
            AssertDoesNotContainsModule(modules, _mod5);
        }
    }
}
