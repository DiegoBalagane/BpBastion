using BpBastion.Application.Identity;
using BpBastion.Application.Settings;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;
using NSubstitute;

namespace BpBastion.Application.Tests.Settings;

public class SettingsHandlersTests
{
    private static readonly ThresholdsDto DefaultThresholds = new(130, 80, 135, 85, 180, 110);

    private readonly InMemorySettings _settings = new();
    private readonly CountingUnitOfWork _unitOfWork = new();
    private readonly InlineTransactionRunner _transactions = new();
    private readonly IAccountService _accounts = Substitute.For<IAccountService>();

    public SettingsHandlersTests()
    {
        _accounts.GetProfileAsync(default, default).ReturnsForAnyArgs(
            Result.Success(new AccountProfile("Ala", "ala@example.test", DateTimeOffset.UnixEpoch)));
        _accounts.UpdateProfileAsync(default, default!, default!, default, default, default).ReturnsForAnyArgs(Result.Success());
    }

    private GetSettingsHandler Reader() => new(_settings, _accounts);

    private UpdateSettingsHandler Updater() => new(_settings, _accounts, _transactions, _unitOfWork, Reader());

    private static UpdateSettingsCommand Command(
        string zone = "Europe/Warsaw",
        TimeOnly? morning = null,
        TimeOnly? evening = null,
        int grace = 120,
        ThresholdsDto? thresholds = null,
        string name = "Ala",
        string email = "ala@example.test",
        bool optOut = false,
        string? password = null) =>
        new(
            TestUsers.Owner,
            zone,
            morning ?? new TimeOnly(7, 0),
            evening ?? new TimeOnly(20, 0),
            grace,
            thresholds ?? DefaultThresholds,
            optOut,
            name,
            email,
            password);

    // ---- Get ----

    [Fact]
    public async Task Get_NothingSaved_ReturnsTheDefaultsMergedWithTheProfile()
    {
        var view = (await Reader().HandleAsync(TestUsers.Owner, CancellationToken.None)).Value;

        view.TimeZoneId.ShouldBe("Europe/Warsaw");
        view.MorningSlotTime.ShouldBe(new TimeOnly(7, 0));
        view.EveningSlotTime.ShouldBe(new TimeOnly(20, 0));
        view.GraceMinutes.ShouldBe(120);
        view.Thresholds.ShouldBe(DefaultThresholds);
        view.ReminderOptOut.ShouldBeFalse();
        view.DisplayName.ShouldBe("Ala");
        view.Email.ShouldBe("ala@example.test");
    }

    [Fact]
    public async Task Get_SavedSettings_AreReturnedInsteadOfDefaults()
    {
        _settings.Add(UserSettings.Create(
            TestUsers.Owner, "UTC", new TimeOnly(6, 30), new TimeOnly(21, 0), 45,
            ThresholdProfile.Create(120, 75, 125, 80, 170, 105).Value, reminderOptOut: true));

        var view = (await Reader().HandleAsync(TestUsers.Owner, CancellationToken.None)).Value;

        view.TimeZoneId.ShouldBe("UTC");
        view.GraceMinutes.ShouldBe(45);
        view.Thresholds.ShouldBe(new ThresholdsDto(120, 75, 125, 80, 170, 105));
        view.ReminderOptOut.ShouldBeTrue();
    }

    [Fact]
    public async Task Get_UnknownAccount_PropagatesTheProfileError()
    {
        _accounts.GetProfileAsync(default, default).ReturnsForAnyArgs(
            Result.Failure<AccountProfile>(Error.NotFound("account.not_found", "no such account")));

        var result = await Reader().HandleAsync(TestUsers.Owner, CancellationToken.None);

        result.Error.Code.ShouldBe("account.not_found");
    }

    // ---- Update: validation ----

    [Theory]
    [InlineData("")]
    [InlineData("Central European Standard Time")] // a Windows display name, not an IANA id
    [InlineData("../../etc/passwd")]
    [InlineData("Not/A/Real/Zone/Id")]
    [InlineData("Mars/Olympus_Mons")]
    public async Task Update_InvalidTimeZone_IsRejected(string zone)
    {
        var result = await Updater().HandleAsync(Command(zone: zone), CancellationToken.None);

        result.Error.ShouldBe(SettingsErrors.InvalidTimeZone);
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Theory]
    [InlineData(20, 0, 7, 0)] // morning after evening
    [InlineData(7, 0, 7, 0)] // equal
    public async Task Update_MorningNotBeforeEvening_IsRejected(int mh, int mm, int eh, int em)
    {
        var result = await Updater().HandleAsync(Command(morning: new TimeOnly(mh, mm), evening: new TimeOnly(eh, em)), CancellationToken.None);

        result.Error.ShouldBe(SettingsErrors.InvalidSlotTimes);
    }

    [Fact]
    public async Task Update_SlotTimeWithSeconds_IsRejected()
    {
        var result = await Updater().HandleAsync(Command(morning: new TimeOnly(7, 0, 30)), CancellationToken.None);

        result.Error.ShouldBe(SettingsErrors.InvalidSlotTimes);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(480, true)]
    [InlineData(481, false)]
    public async Task Update_GraceBounds_AreInclusive(int grace, bool accepted)
    {
        var result = await Updater().HandleAsync(Command(grace: grace), CancellationToken.None);

        result.IsSuccess.ShouldBe(accepted);
        if (!accepted)
        {
            result.Error.ShouldBe(SettingsErrors.InvalidGrace);
        }
    }

    [Fact]
    public async Task Update_ThresholdsOutsideSafeBounds_ReturnTheDomainError_AndSaveNothing()
    {
        var result = await Updater().HandleAsync(Command(thresholds: DefaultThresholds with { NormalSystolicBelow = 99 }), CancellationToken.None);

        result.Error.ShouldBe(ThresholdErrors.OutsideSafeBounds);
        _unitOfWork.Saves.ShouldBe(0);
        await _accounts.DidNotReceiveWithAnyArgs().UpdateProfileAsync(default, default!, default!, default, default, default);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\nname")]
    public async Task Update_InvalidDisplayName_IsRejected(string name)
    {
        var result = await Updater().HandleAsync(Command(name: name), CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.InvalidDisplayName);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("a@b")]
    [InlineData("")]
    public async Task Update_InvalidEmail_IsRejected(string email)
    {
        var result = await Updater().HandleAsync(Command(email: email), CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.InvalidEmail);
    }

    // ---- Update: persistence ----

    [Fact]
    public async Task Update_FirstSave_CreatesTheSettingsRowInsideATransaction()
    {
        var view = (await Updater().HandleAsync(
            Command(zone: "UTC", grace: 30, optOut: true, thresholds: new ThresholdsDto(125, 78, 132, 84, 175, 108)),
            CancellationToken.None)).Value;

        var saved = _settings.All.ShouldHaveSingleItem();
        saved.TimeZoneId.ShouldBe("UTC");
        saved.GraceMinutes.ShouldBe(30);
        saved.ReminderOptOut.ShouldBeTrue();
        saved.Thresholds.CriticalSystolicFrom.ShouldBe(175);
        view.TimeZoneId.ShouldBe("UTC"); // the response is the re-read, effective state
        _transactions.Runs.ShouldBe(1);
        _unitOfWork.Saves.ShouldBe(1);
    }

    [Fact]
    public async Task Update_ExistingSettings_AreReplacedNotDuplicated()
    {
        _settings.Add(UserSettings.Create(TestUsers.Owner, "UTC", new TimeOnly(6, 0), new TimeOnly(18, 0), 10, ThresholdProfile.Default));

        await Updater().HandleAsync(Command(zone: "Europe/Warsaw", grace: 90), CancellationToken.None);

        var saved = _settings.All.ShouldHaveSingleItem();
        saved.TimeZoneId.ShouldBe("Europe/Warsaw");
        saved.GraceMinutes.ShouldBe(90);
        saved.MorningSlotTime.ShouldBe(new TimeOnly(7, 0));
    }

    [Fact]
    public async Task Update_NormalisesNameAndEmailBeforeTheAccountUpdate()
    {
        await Updater().HandleAsync(Command(name: "  Ala  ", email: "  ala@example.test "), CancellationToken.None);

        await _accounts.Received(1).UpdateProfileAsync(
            TestUsers.Owner, "Ala", "ala@example.test", null, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_WhenTheAccountUpdateFails_SettingsAreNotWritten_AndTheErrorIsReturned()
    {
        _accounts.UpdateProfileAsync(default, default!, default!, default, default, default).ReturnsForAnyArgs(AccountErrors.PasswordRequiredForEmailChange);

        var result = await Updater().HandleAsync(Command(email: "new@example.test"), CancellationToken.None);

        result.Error.ShouldBe(AccountErrors.PasswordRequiredForEmailChange);
        _settings.All.ShouldBeEmpty();
        _unitOfWork.Saves.ShouldBe(0);
    }

    [Fact]
    public async Task Update_ForwardsTheCurrentPasswordForEmailChanges()
    {
        await Updater().HandleAsync(Command(email: "new@example.test", password: "correct horse"), CancellationToken.None);

        await _accounts.Received(1).UpdateProfileAsync(
            TestUsers.Owner, "Ala", "new@example.test", "correct horse", null, Arg.Any<CancellationToken>());
    }

    private sealed class InMemorySettings : IUserSettingsRepository
    {
        private readonly List<UserSettings> _all = [];

        public IReadOnlyList<UserSettings> All => _all;

        public Task<UserSettings?> GetAsync(UserId userId, CancellationToken cancellationToken) =>
            Task.FromResult(_all.Find(s => s.Id == userId));

        public void Add(UserSettings settings) => _all.Add(settings);
    }
}
