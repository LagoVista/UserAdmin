using System.Threading.Tasks;
using LagoVista.Core.Models;
using LagoVista.UserAdmin.Models.Apps;
using LagoVista.UserAdmin.Models.Users;
using LagoVista.UserAdmin.Repos.Repos.Account;
using Moq;
using NUnit.Framework;

namespace LagoVista.UserAdmin.Auth.Tests
{
    [TestFixture]
    public sealed class AppUserInboxOwnershipTests
    {
        private const string Partition = "org-user";
        private const string Row = "row";
        private static readonly EntityHeader Org = new EntityHeader { Id = "org" };
        private static readonly EntityHeader User = new EntityHeader { Id = "user" };

        private static AppUserInboxManager Manager(Mock<IAppUserInboxRepo> repo)
            => new AppUserInboxManager(repo.Object, new Mock<ISystemNotificationsRepo>().Object);

        private static AppUserInboxItem Item() => new AppUserInboxItem
        {
            PartitionKey = Partition, RowKey = Row, OrgId = Org.Id, UserId = User.Id
        };

        [TestCase("other-user")]
        [TestCase("org-other")]
        [TestCase("public")]
        public async Task Foreign_Partition_Is_Denied_Before_Storage_Access(string partition)
        {
            var repo = new Mock<IAppUserInboxRepo>(MockBehavior.Strict);
            var manager = Manager(repo);
            Assert.That((await manager.MarkAsReadAsync(partition, Row, Org, User)).Successful, Is.False);
            Assert.That((await manager.DeleteItemAsync(partition, Row, Org, User)).Successful, Is.False);
            repo.VerifyNoOtherCalls();
        }

        [Test]
        public async Task Missing_Identity_Or_Row_Is_Denied()
        {
            var repo = new Mock<IAppUserInboxRepo>(MockBehavior.Strict);
            var manager = Manager(repo);
            Assert.That((await manager.MarkAsReadAsync(Partition, Row, null, User)).Successful, Is.False);
            Assert.That((await manager.DeleteItemAsync(Partition, Row, Org, null)).Successful, Is.False);
            Assert.That((await manager.DeleteItemAsync(Partition, "", Org, User)).Successful, Is.False);
            repo.VerifyNoOtherCalls();
        }

        [TestCase("missing")]
        [TestCase("user")]
        [TestCase("org")]
        [TestCase("row")]
        [TestCase("partition")]
        public async Task Missing_Or_Mismatched_Record_Is_Not_Mutated(string mismatch)
        {
            var item = Item();
            switch (mismatch)
            {
                case "missing": item = null; break;
                case "user": item.UserId = "foreign"; break;
                case "org": item.OrgId = "foreign"; break;
                case "row": item.RowKey = "foreign"; break;
                case "partition": item.PartitionKey = "foreign"; break;
            }

            var repo = new Mock<IAppUserInboxRepo>(MockBehavior.Strict);
            repo.Setup(x => x.GetItemInboxItemAsync(Partition, Row)).ReturnsAsync(item);
            var manager = Manager(repo);
            Assert.That((await manager.MarkAsReadAsync(Partition, Row, Org, User)).Successful, Is.False);
            Assert.That((await manager.DeleteItemAsync(Partition, Row, Org, User)).Successful, Is.False);
            repo.Verify(x => x.GetItemInboxItemAsync(Partition, Row), Times.Exactly(2));
            repo.VerifyNoOtherCalls();
        }

        [Test]
        public async Task Owned_Item_Is_Marked_Once_And_Can_Be_Deleted()
        {
            var item = Item();
            var repo = new Mock<IAppUserInboxRepo>(MockBehavior.Strict);
            repo.Setup(x => x.GetItemInboxItemAsync(Partition, Row)).ReturnsAsync(item);
            repo.Setup(x => x.UpdateInboxItemAsync(item)).Returns(Task.CompletedTask);
            repo.Setup(x => x.DeleteItemAsync(Partition, Row)).Returns(Task.CompletedTask);
            var manager = Manager(repo);
            Assert.That((await manager.MarkAsReadAsync(Partition, Row, Org, User)).Successful, Is.True);
            Assert.That(item.Viewed, Is.True);
            var timestamp = item.ViewedTimeStamp;
            Assert.That(timestamp, Is.Not.Null.And.Not.Empty);
            Assert.That((await manager.MarkAsReadAsync(Partition, Row, Org, User)).Successful, Is.True);
            Assert.That(item.ViewedTimeStamp, Is.EqualTo(timestamp));
            Assert.That((await manager.DeleteItemAsync(Partition, Row, Org, User)).Successful, Is.True);
            repo.Verify(x => x.UpdateInboxItemAsync(item), Times.Once);
            repo.Verify(x => x.DeleteItemAsync(Partition, Row), Times.Once);
            repo.Verify(x => x.GetItemInboxItemAsync(Partition, Row), Times.Exactly(3));
            repo.VerifyNoOtherCalls();
        }
    }
}
