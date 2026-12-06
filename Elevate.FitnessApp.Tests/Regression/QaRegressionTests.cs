using System.Linq.Expressions;
using System.Text.Json;
using AuthService.Domain.Entities;
using AuthService.Features.ForgotPassword;
using AuthService.Features.Logout;
using AuthService.Features.RefreshToken;
using AuthService.Features.VerifyOtp;
using AuthService.Infrastructure.Persistence;
using AuthService.Infrastructure.Persistence.Repositories;
using AuthService.Infrastructure.Services;
using AuthService.Infrastructure.Services.Interfaces;
using AuthService.BuildingBlocks.Interfaces;
using BuildingBlocks.Contracts.Subscription;
using FCEService.Domain.Enums;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Moq;
using ProgressService.Domain.Entities;
using ProgressService.Features.WorkoutCompletion;
using ProgressService.Infrastructure.Persistence;
using SubscriptionService.Domain.Contracts;
using SubRepos = SubscriptionService.Domain.Contracts.Repositories;
using SubscriptionService.Domain.Entities;
using SubscriptionService.Features.CancelSubscription;
using SubscriptionService.Features.UpgradeToPremium;
using SubscriptionService.Infrastructure.Services;
using WorkoutService.Domain.Entities;
using WorkoutService.Domain.Enums;
using WorkoutService.Feature.GetWorkOutsByPlanId;
using WorkoutService.Infrastructure.Persistence;
using WorkoutRepos = WorkoutService.Infrastructure.Persistence.Repositries;
using Xunit;
using ProgressUnitOfWork = ProgressService.Infrastructure.Persistence.Repositories.UnitOfWork;

namespace Elevate.FitnessApp.Tests.Regression
{
    /// <summary>
    /// Regression tests for the defects in FITNESS_QUALITY_ASSESSMENT.md. Each test name
    /// carries the QA issue ID it guards.
    /// </summary>
    public class QaRegressionTests
    {
        // ---------- Subscription (QA-002, QA-003) ----------

        private static (UpgradeToPremiumHandler Handler, UserSubscription? Stored) UpgradeHandlerWith(UserSubscription? existing)
        {
            var subs = new Mock<SubRepos.IGenericRepository<UserSubscription>>();
            subs.Setup(r => r.GetOneAsync(It.IsAny<Expression<Func<UserSubscription, bool>>>())).ReturnsAsync(existing);
            var billingLogs = new Mock<SubRepos.IGenericRepository<BillingLog>>();
            var billing = new Mock<IBillingService>();
            billing.Setup(b => b.AuthorizeAsync(It.IsAny<Guid>(), It.IsAny<SubscriptionTier>(), It.IsAny<int>()))
                .ReturnsAsync(new BillingResult(true, 199.99m, "ref", "EGP"));
            var publish = new Mock<IPublishEndpoint>();
            return (new UpgradeToPremiumHandler(subs.Object, billingLogs.Object, publish.Object, billing.Object), existing);
        }

        [Fact]
        public async Task QA_002_Extending_An_Active_Subscription_Adds_To_The_Current_Expiry()
        {
            var currentExpiry = DateTime.UtcNow.AddMonths(12);
            var existing = new UserSubscription
            {
                UserId = Guid.NewGuid(), Tier = SubscriptionTier.Premium, Status = "Active",
                StartsAt = DateTime.UtcNow, ExpiresAt = currentExpiry
            };
            var (handler, stored) = UpgradeHandlerWith(existing);

            var result = await handler.Handle(new UpgradeToPremiumCommand(existing.UserId, SubscriptionTier.Premium, 1), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(currentExpiry.AddMonths(1), stored!.ExpiresAt);
            Assert.Equal(currentExpiry.AddMonths(1), result.Value.ExpiresAt);
        }

        [Fact]
        public async Task QA_002_Upgrading_After_Expiry_Starts_From_Now()
        {
            var existing = new UserSubscription
            {
                UserId = Guid.NewGuid(), Tier = SubscriptionTier.Premium, Status = "Active",
                ExpiresAt = DateTime.UtcNow.AddDays(-3)
            };
            var (handler, stored) = UpgradeHandlerWith(existing);

            await handler.Handle(new UpgradeToPremiumCommand(existing.UserId, SubscriptionTier.Premium, 1), default);

            Assert.InRange(stored!.ExpiresAt, DateTime.UtcNow.AddMonths(1).AddMinutes(-1), DateTime.UtcNow.AddMonths(1).AddMinutes(1));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        [InlineData(13)]
        public async Task QA_029_Invalid_Duration_Is_A_Validation_Error_Not_A_500(int months)
        {
            var (handler, _) = UpgradeHandlerWith(null);

            var result = await handler.Handle(new UpgradeToPremiumCommand(Guid.NewGuid(), SubscriptionTier.Premium, months), default);

            Assert.True(result.IsFailure);
            Assert.Equal("VAL_INVALID_DURATION", result.Errors[0].Code);
        }

        [Fact]
        public async Task QA_003_Upgrade_Turns_On_AutoRenew_So_Cancel_Succeeds_Once()
        {
            UserSubscription? added = null;
            var subs = new Mock<SubRepos.IGenericRepository<UserSubscription>>();
            subs.Setup(r => r.GetOneAsync(It.IsAny<Expression<Func<UserSubscription, bool>>>())).ReturnsAsync(() => added);
            subs.Setup(r => r.Add(It.IsAny<UserSubscription>())).Callback<UserSubscription>(s => added = s);
            var billing = new Mock<IBillingService>();
            billing.Setup(b => b.AuthorizeAsync(It.IsAny<Guid>(), It.IsAny<SubscriptionTier>(), It.IsAny<int>()))
                .ReturnsAsync(new BillingResult(true, 199.99m, "ref", "EGP"));
            var upgrade = new UpgradeToPremiumHandler(subs.Object, new Mock<SubRepos.IGenericRepository<BillingLog>>().Object,
                new Mock<IPublishEndpoint>().Object, billing.Object);
            var userId = Guid.NewGuid();

            await upgrade.Handle(new UpgradeToPremiumCommand(userId, SubscriptionTier.Premium, 1), default);
            Assert.True(added!.AutoRenew);

            var cancel = new CancelSubscriptionHandler(subs.Object);
            var first = await cancel.Handle(new CancelSubscriptionCommand(userId), default);
            var second = await cancel.Handle(new CancelSubscriptionCommand(userId), default);

            Assert.True(first.IsSuccess);
            Assert.False(added.AutoRenew);
            Assert.Equal("Active", added.Status);
            Assert.True(second.IsFailure);
            Assert.Equal("RES_ALREADY_CANCELED", second.Errors[0].Description);
        }

        // ---------- Auth (QA-004, QA-011, QA-016, QA-017) ----------

        private static AuthDbContext NewAuthDb() => new(new DbContextOptionsBuilder<AuthDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        private static IConfiguration AuthConfig() => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "SuperSecretLongKeyForElevateFitnessAppTestingOnly12345!",
                ["Jwt:Issuer"] = "AuthService",
                ["Jwt:Audience"] = "Elevate"
            }).Build();

        private static async Task<ApplicationUser> AddUser(AuthDbContext db, string email = "user@example.com")
        {
            var user = new ApplicationUser { Id = Guid.NewGuid(), Email = email, UserName = email, FirstName = "A", LastName = "B", PasswordHash = "not-a-real-hash", CreatedAt = DateTime.UtcNow };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            return user;
        }

        [Fact]
        public async Task QA_004_Auth_Consumer_Marks_User_Premium()
        {
            await using var db = NewAuthDb();
            var user = await AddUser(db);
            var consumer = new AuthService.Infrastructure.Messaging.Consumers.PremiumStatusConsumer(
                db, Microsoft.Extensions.Logging.Abstractions.NullLogger<AuthService.Infrastructure.Messaging.Consumers.PremiumStatusConsumer>.Instance);
            var context = new Mock<ConsumeContext<SubscriptionUpgradedEvent>>();
            context.Setup(c => c.Message).Returns(new SubscriptionUpgradedEvent { UserId = user.Id, Plan = "Premium", IsPremium = true });

            await consumer.Consume(context.Object);

            Assert.True((await db.Users.SingleAsync(u => u.Id == user.Id)).IsPremium);
        }

        [Fact]
        public async Task QA_011_Refresh_Revokes_Only_The_Presented_Token()
        {
            await using var db = NewAuthDb();
            var user = await AddUser(db);
            db.RefreshTokens.AddRange(
                new AuthService.Domain.Entities.RefreshToken { UserId = user.Id, Token = "laptop", ExpiresAt = DateTime.UtcNow.AddDays(1) },
                new AuthService.Domain.Entities.RefreshToken { UserId = user.Id, Token = "phone", ExpiresAt = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
            var handler = new RefreshTokenHandler(new GenericRepository<ApplicationUser>(db), new JwtService(AuthConfig()), new RefreshTokenRepository(db));

            var result = await handler.Handle(new RefreshTokenCommand("laptop"), default);

            Assert.True(result.IsSuccess);
            Assert.NotNull((await db.RefreshTokens.SingleAsync(t => t.Token == "laptop")).RevokedAt);
            Assert.Null((await db.RefreshTokens.SingleAsync(t => t.Token == "phone")).RevokedAt);
            var phoneStillWorks = await handler.Handle(new RefreshTokenCommand("phone"), default);
            Assert.True(phoneStillWorks.IsSuccess);
        }

        [Fact]
        public async Task QA_011_Logout_With_A_Refresh_Token_Ends_Only_That_Session()
        {
            await using var db = NewAuthDb();
            var user = await AddUser(db);
            db.RefreshTokens.AddRange(
                new AuthService.Domain.Entities.RefreshToken { UserId = user.Id, Token = "laptop", ExpiresAt = DateTime.UtcNow.AddDays(1) },
                new AuthService.Domain.Entities.RefreshToken { UserId = user.Id, Token = "phone", ExpiresAt = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
            var currentUser = new Mock<ICurrentUser>();
            currentUser.Setup(c => c.UserId).Returns(user.Id.ToString());
            var handler = new LogoutCommandHandler(currentUser.Object, new RefreshTokenRepository(db));

            var result = await handler.Handle(new LogoutCommand("phone"), default);

            Assert.True(result.IsSuccess);
            Assert.NotNull((await db.RefreshTokens.SingleAsync(t => t.Token == "phone")).RevokedAt);
            Assert.Null((await db.RefreshTokens.SingleAsync(t => t.Token == "laptop")).RevokedAt);
        }

        [Fact]
        public async Task QA_016_Forgot_Password_Answers_The_Same_For_Unknown_Emails()
        {
            await using var db = NewAuthDb();
            await AddUser(db, "known@example.com");
            var email = new Mock<IEmailService>();
            var handler = new ForgotPasswordCommandHandler(new GenericRepository<ApplicationUser>(db), new OtpRepository(db), email.Object);

            var known = await handler.Handle(new ForgotPasswordCommand("known@example.com"), default);
            var unknown = await handler.Handle(new ForgotPasswordCommand("nobody@example.com"), default);
            var knownAgain = await handler.Handle(new ForgotPasswordCommand("known@example.com"), default);

            Assert.True(known.IsSuccess);
            Assert.True(unknown.IsSuccess);
            Assert.True(knownAgain.IsSuccess); // inside the resend cooldown: no 429 that would confirm the account
            email.Verify(e => e.SendAsync("known@example.com", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
            email.Verify(e => e.SendAsync("nobody@example.com", It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task QA_017_Otp_Is_Locked_After_Five_Wrong_Guesses()
        {
            await using var db = NewAuthDb();
            await AddUser(db, "known@example.com");
            var otps = new OtpRepository(db);
            db.OtpCodes.Add(new OtpCode
            {
                Email = "known@example.com", Code = otps.Hash("123456"),
                CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(10)
            });
            await db.SaveChangesAsync();
            var handler = new VerifyOtpCommandHandler(otps, new JwtService(AuthConfig()), new GenericRepository<ApplicationUser>(db));

            for (var i = 0; i < 4; i++)
                Assert.Equal("AUTH_INVALID_OTP", (await handler.Handle(new VerifyOtpCommand("known@example.com", "000000"), default)).Errors[0].Code);
            Assert.Equal("AUTH_OTP_LOCKED", (await handler.Handle(new VerifyOtpCommand("known@example.com", "000000"), default)).Errors[0].Code);

            // Even the right code no longer works once locked.
            var correct = await handler.Handle(new VerifyOtpCommand("known@example.com", "123456"), default);
            Assert.True(correct.IsFailure);
        }

        // ---------- FCE enums (QA-005) ----------

        private sealed record GoalPayload(FitnessGoal Goal, ActivityLevel ActivityLevel);

        [Theory]
        [InlineData("\"GetFitter\"")]
        [InlineData("\"Get Fitter\"")]
        [InlineData("\"get fitter\"")]
        [InlineData("2")]
        public void QA_005_Goal_Accepts_Name_EnumMember_And_Number(string json)
        {
            Assert.Equal(FitnessGoal.GetFitter, JsonSerializer.Deserialize<FitnessGoal>(json));
        }

        [Fact]
        public void QA_005_Enum_Values_Round_Trip()
        {
            var original = new GoalPayload(FitnessGoal.LearnTheBasic, ActivityLevel.TrueBeast);
            var json = JsonSerializer.Serialize(original);

            Assert.Contains("\"Learn the Basic\"", json);
            Assert.Equal(original, JsonSerializer.Deserialize<GoalPayload>(json));
            // What the API returns elsewhere (ToString() names) must be accepted back too.
            Assert.Equal(original, JsonSerializer.Deserialize<GoalPayload>("{\"Goal\":\"LearnTheBasic\",\"ActivityLevel\":\"TrueBeast\"}"));
        }

        [Fact]
        public void QA_005_Unknown_Goal_Is_Rejected()
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FitnessGoal>("\"Fly\""));
        }

        // ---------- Progress (QA-006) ----------

        [Fact]
        public async Task QA_006_Completing_A_Workout_Records_The_Completion_Time()
        {
            var options = new DbContextOptionsBuilder<ProgressDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            await using var db = new ProgressDbContext(options);
            var userId = Guid.NewGuid();
            db.Set<SessionReadModel>().Add(new SessionReadModel { SessionId = "s1", UserId = userId.ToString(), IsActive = true });
            await db.SaveChangesAsync();
            var handler = new WorkoutCompletionHandler(new ProgressUnitOfWork(db), new WorkOutCompletionValidator(), new Mock<IPublishEndpoint>().Object);

            var before = DateTime.UtcNow;
            var result = await handler.Handle(new WorkoutCompletionCommand
            {
                WorkoutId = 1, UserId = userId, SessionId = "s1", DurationInMinutes = 30, CaloriesBurned = 200, Rating = 4
            }, default);

            Assert.True(result.IsSuccess);
            var log = await db.Set<WorkoutLog>().SingleAsync();
            Assert.InRange(log.CompletedAt, before, DateTime.UtcNow);
            Assert.NotEqual(default, (await db.Set<UserStatistic>().SingleAsync()).UpdatedAt);
        }

        // ---------- Workout plans (QA-009) ----------

        [Theory]
        [InlineData("get-fitter-hard", "GetFitter")]
        [InlineData("lose-weight-weak", "LoseWeight")]
        [InlineData("gain-more-flexible-normal", "GainMoreFlexible")]
        public void QA_009_Fce_Plan_Ids_Map_To_A_Goal(string planId, string goal)
        {
            Assert.True(FcePlanIdMapper.TryGetGoal(planId, out var mapped));
            Assert.Equal(goal, mapped);
        }

        [Theory]
        [InlineData("plan-foundation")]
        [InlineData("get-fitter")]
        [InlineData("")]
        public void QA_009_Other_Ids_Are_Not_Mapped(string planId)
        {
            Assert.False(FcePlanIdMapper.TryGetGoal(planId, out _));
        }

        [Fact]
        public async Task QA_009_Workouts_By_Fce_Plan_Id_Returns_Workouts_For_That_Goal()
        {
            var options = new DbContextOptionsBuilder<WorkoutDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
            await using var db = new WorkoutDbContext(options);
            db.Set<WorkoutPlan>().AddRange(
                new WorkoutPlan { PlanId = "plan-core", Name = "Core", Description = "d", Goal = "GetFitter", Status = "Active", Difficulty = WorkOutPlanDifficulty.beginner },
                new WorkoutPlan { PlanId = "plan-burn", Name = "Burn", Description = "d", Goal = "LoseWeight", Status = "Active", Difficulty = WorkOutPlanDifficulty.intermediate });
            db.Set<Workout>().AddRange(
                new Workout { WorkoutId = 1, PlanId = "plan-core", Name = "Core 1", Category = WorkOutCategory.stomach, DurationInMinutes = 20, Difficulty = WorkOutDiffeculty.beginner },
                new Workout { WorkoutId = 2, PlanId = "plan-burn", Name = "Burn 1", Category = WorkOutCategory.fullBody, DurationInMinutes = 25, Difficulty = WorkOutDiffeculty.intermediate });
            await db.SaveChangesAsync();
            var handler = new GetWorkOutsByPlanIdQueryHandler(new WorkoutRepos.GenaricRepository<Workout>(db));

            var fitter = await handler.Handle(new GetWorkOutsByPlanIdQuery("get-fitter-hard"), default);
            var basics = await handler.Handle(new GetWorkOutsByPlanIdQuery("learn-the-basic-weak"), default);
            var direct = await handler.Handle(new GetWorkOutsByPlanIdQuery("plan-burn"), default);

            Assert.Equal(new[] { 1 }, fitter.Data!.Select(w => w.WorkoutId));
            Assert.Equal(new[] { 1 }, basics.Data!.Select(w => w.WorkoutId)); // no LearnTheBasic plan: beginner fallback
            Assert.Equal(new[] { 2 }, direct.Data!.Select(w => w.WorkoutId));
        }
    }
}
