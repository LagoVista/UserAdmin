using LagoVista.CloudStorage.Storage;
using LagoVista.Core.Interfaces;
using LagoVista.IoT.Logging.Loggers;
using LagoVista.UserAdmin.Models.Security;
using LagoVista.UserAdmin.Repos.Repos.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LagoVista.UserAdmin.Tests.User
{
    [TestClass]
    public class AccessLogRepoTests
    {
        private readonly Mock<IActivityRecordStore<AccessLog>> _store = new();
        private readonly Mock<IBackgroundServiceTaskQueue> _queue = new();
        private readonly Mock<IAdminLogger> _logger = new();
        private Func<CancellationToken, Task> _work;
        private AccessLogRepo _repo;

        [TestInitialize]
        public void Initialize()
        {
            _queue.Setup(q => q.QueueBackgroundWorkItemAsync(It.IsAny<Func<CancellationToken, Task>>()))
                .Callback((Func<CancellationToken, Task> work) => _work = work)
                .Returns(Task.CompletedTask);
            _store.Setup(s => s.InsertAsync(It.IsAny<AccessLog>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _repo = new AccessLogRepo(_store.Object, _queue.Object, _logger.Object);
        }

        [TestMethod]
        public async Task MissingOrganizationIsRejectedAndLogsSubmissionStack()
        {
            _repo.AddActivity(new AccessLog { OrganizationId = " ", Details = "private-payload" });
            await _work(CancellationToken.None);
            var exception = _logger.Invocations.SelectMany(i => i.Arguments).OfType<InvalidOperationException>().Single();
            StringAssert.Contains(exception.Message, "AccessLog requires OrganizationId");
            StringAssert.Contains(exception.Message, "Submission stack:");
            StringAssert.Contains(exception.Message, nameof(MissingOrganizationIsRejectedAndLogsSubmissionStack));
            Assert.IsFalse(exception.Message.Contains("private-payload"));
            _store.Verify(s => s.InsertAsync(It.IsAny<AccessLog>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [TestMethod]
        public async Task AsyncSubmissionRetainsValidationAndCaller()
        {
            await _repo.AddActivityAsync(new AccessLog());
            var exception = await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => _work(CancellationToken.None));
            StringAssert.Contains(exception.Message, nameof(AsyncSubmissionRetainsValidationAndCaller));
            _store.Verify(s => s.InsertAsync(It.IsAny<AccessLog>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [TestMethod]
        public async Task ValidTenantAuditRecordsStillPersist()
        {
            var record = new AccessLog { OrganizationId = "tenant", UserId = "user", Authorized = true };
            _repo.AddActivity(record);
            await _work(CancellationToken.None);
            _store.Verify(s => s.InsertAsync(record, It.IsAny<CancellationToken>()), Times.Once);
            Assert.AreEqual("tenant", record.OrganizationId);
            Assert.IsFalse(String.IsNullOrWhiteSpace(record.Id));
            Assert.AreNotEqual(default(DateTime), record.CreationDate);
            Assert.AreEqual(0, _logger.Invocations.Count);
        }
    }
}
