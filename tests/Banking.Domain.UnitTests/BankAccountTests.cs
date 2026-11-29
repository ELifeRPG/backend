using ELifeRPG.Banking.Domain;
using ELifeRPG.Banking.Domain.Events;
using ELifeRPG.Banking.Domain.Exceptions;
using ELifeRPG.Shared.Kernel;
using Xunit;

namespace ELifeRPG.Banking.Domain.UnitTests;

public class BankAccountTests
{
    private static readonly CharacterId Owner = new(Guid.NewGuid());
    private static readonly CompanyId OwnerCompany = new(Guid.NewGuid());
    private static readonly Booking Booking = ELifeRPG.Banking.Domain.Booking.New(new GameServerId(Guid.NewGuid()));

    private static BankAccount CreatePersonalAccount(
        decimal feeBase = 0.20m, decimal feeMultiplier = 0.02m, BankId? bankId = null, CharacterId? owner = null)
    {
        var domainEvent = new BankAccountOpened(
            new BankAccountId(Guid.NewGuid()),
            bankId ?? new BankId(Guid.NewGuid()),
            BankAccountType.Personal,
            owner ?? Owner,
            null,
            "EL90FEBK0123456789",
            feeBase,
            feeMultiplier);

        return BankAccount.Create(domainEvent);
    }

    private static BankAccount CreateCorporateAccount(decimal feeBase = 0.20m, decimal feeMultiplier = 0.02m, BankId? bankId = null)
    {
        var domainEvent = new BankAccountOpened(
            new BankAccountId(Guid.NewGuid()),
            bankId ?? new BankId(Guid.NewGuid()),
            BankAccountType.Corporate,
            null,
            OwnerCompany,
            "EL27FEBK9876543210",
            feeBase,
            feeMultiplier);

        return BankAccount.Create(domainEvent);
    }

    [Fact]
    public void Create_Personal_SetsPropertiesFromEvent()
    {
        var account = CreatePersonalAccount();

        Assert.Equal(BankAccountType.Personal, account.Type);
        Assert.Equal(Owner, account.OwnerCharacterId);
        Assert.Null(account.OwnerCompanyId);
        Assert.Equal("EL90FEBK0123456789", account.Number);
        Assert.Equal(0m, account.Balance);
    }

    [Fact]
    public void Create_Corporate_SetsPropertiesFromEvent()
    {
        var account = CreateCorporateAccount();

        Assert.Equal(BankAccountType.Corporate, account.Type);
        Assert.Equal(OwnerCompany, account.OwnerCompanyId);
        Assert.Null(account.OwnerCharacterId);
    }

    [Fact]
    public void Deposit_AddsAmountMinusFee()
    {
        var account = CreatePersonalAccount();

        var domainEvent = account.Deposit(Booking, Owner, 100m);

        Assert.Equal(2.2m, domainEvent.Fee);
        Assert.Equal(97.8m, account.Balance);
    }

    [Fact]
    public void Deposit_RoundsTheFeeToWholeCentsHalfAwayFromZero()
    {
        // 0.20 + 0.25 * 0.02 = 0.205
        var account = CreatePersonalAccount();

        var domainEvent = account.Deposit(Booking, Owner, 0.25m);

        Assert.Equal(0.21m, domainEvent.Fee);
        Assert.Equal(0.04m, account.Balance);
    }

    [Fact]
    public void Withdraw_RoundsTheFeeAndKeepsTheBalanceInWholeCents()
    {
        // 0.20 + 33.33 * 0.02 = 0.8666
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);

        var domainEvent = account.Withdraw(Booking, Owner, isAuthorized: true, 33.33m);

        Assert.Equal(0.87m, domainEvent.Fee);
        Assert.Equal(97.8m - 33.33m - 0.87m, account.Balance);
        Assert.True(Money.IsWholeCents(account.Balance));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.005")]
    public void Deposit_WithInvalidAmount_Throws(string amount)
    {
        var account = CreatePersonalAccount();

        Assert.Throws<ArgumentOutOfRangeException>(() => account.Deposit(Booking, Owner, decimal.Parse(amount)));
    }

    [Fact]
    public void Withdraw_WithFractionalCentAmount_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);

        Assert.Throws<ArgumentOutOfRangeException>(() => account.Withdraw(Booking, Owner, isAuthorized: true, 1.005m));
    }

    [Fact]
    public void TransferOut_WithFractionalCentAmount_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => account.TransferOut(Booking, Owner, isAuthorized: true, CreatePersonalAccount(), 1.005m));
    }

    [Fact]
    public void Withdraw_WhenAuthorized_SubtractsAmountPlusFee()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);

        var domainEvent = account.Withdraw(Booking, Owner, isAuthorized: true, 50m);

        Assert.Equal(Owner, domainEvent.CharacterId);
        Assert.Equal(1.2m, domainEvent.Fee);
        Assert.Equal(97.8m - 51.2m, account.Balance);
    }

    [Fact]
    public void Withdraw_WhenNotAuthorized_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);
        var otherCharacter = new CharacterId(Guid.NewGuid());

        Assert.Throws<BankAccountAuthorizationException>(() => account.Withdraw(Booking, otherCharacter, isAuthorized: false, 10m));
    }

    [Fact]
    public void Withdraw_OnCorporateAccount_WhenAuthorized_Succeeds()
    {
        var account = CreateCorporateAccount();
        account.Deposit(Booking, Owner, 100m);
        var actingCharacter = new CharacterId(Guid.NewGuid());

        var domainEvent = account.Withdraw(Booking, actingCharacter, isAuthorized: true, 50m);

        Assert.Equal(actingCharacter, domainEvent.CharacterId);
        Assert.Equal(97.8m - 51.2m, account.Balance);
    }

    [Fact]
    public void Withdraw_InsufficientBalance_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 10m);

        Assert.Throws<InsufficientBalanceException>(() => account.Withdraw(Booking, Owner, isAuthorized: true, 1000m));
    }

    [Fact]
    public void TransferOut_WhenAuthorized_SubtractsAmountPlusFee()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);
        var target = CreatePersonalAccount();

        var domainEvent = account.TransferOut(Booking, Owner, isAuthorized: true, target, 50m);

        Assert.Equal(target.Id, domainEvent.TargetBankAccountId);
        Assert.Equal(1.2m, domainEvent.Fee);
        Assert.Equal(97.8m - 51.2m, account.Balance);
    }

    [Fact]
    public void TransferOut_BetweenOwnPersonalAccountsAtSameBank_IsFree()
    {
        var bankId = new BankId(Guid.NewGuid());
        var account = CreatePersonalAccount(bankId: bankId);
        account.Deposit(Booking, Owner, 100m);
        var balanceBefore = account.Balance;
        var target = CreatePersonalAccount(bankId: bankId);

        var domainEvent = account.TransferOut(Booking, Owner, isAuthorized: true, target, 50m);

        Assert.Equal(0m, domainEvent.Fee);
        Assert.Equal(balanceBefore - 50m, account.Balance);
    }

    [Fact]
    public void TransferOut_CanMoveTheWholeBalanceBetweenOwnAccountsAtSameBank()
    {
        var bankId = new BankId(Guid.NewGuid());
        var account = CreatePersonalAccount(bankId: bankId);
        account.Deposit(Booking, Owner, 100m);
        var target = CreatePersonalAccount(bankId: bankId);

        account.TransferOut(Booking, Owner, isAuthorized: true, target, account.Balance);

        Assert.Equal(0m, account.Balance);
    }

    [Fact]
    public void TransferOut_ToOwnPersonalAccountAtAnotherBank_PaysFee()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);
        var target = CreatePersonalAccount(owner: Owner);

        var domainEvent = account.TransferOut(Booking, Owner, isAuthorized: true, target, 50m);

        Assert.Equal(1.2m, domainEvent.Fee);
    }

    [Fact]
    public void TransferOut_ToAnotherCharactersAccountAtSameBank_PaysFee()
    {
        var bankId = new BankId(Guid.NewGuid());
        var account = CreatePersonalAccount(bankId: bankId);
        account.Deposit(Booking, Owner, 100m);
        var target = CreatePersonalAccount(bankId: bankId, owner: new CharacterId(Guid.NewGuid()));

        var domainEvent = account.TransferOut(Booking, Owner, isAuthorized: true, target, 50m);

        Assert.Equal(1.2m, domainEvent.Fee);
    }

    [Fact]
    public void TransferOut_BetweenPersonalAndCorporateAccountsAtSameBank_PaysFee()
    {
        var bankId = new BankId(Guid.NewGuid());
        var personal = CreatePersonalAccount(bankId: bankId);
        personal.Deposit(Booking, Owner, 100m);
        var corporate = CreateCorporateAccount(bankId: bankId);
        corporate.Deposit(Booking, Owner, 100m);

        Assert.Equal(1.2m, personal.TransferOut(Booking, Owner, isAuthorized: true, corporate, 50m).Fee);
        Assert.Equal(1.2m, corporate.TransferOut(Booking, Owner, isAuthorized: true, personal, 50m).Fee);
    }

    [Fact]
    public void TransferOut_WhenNotAuthorized_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);
        var otherCharacter = new CharacterId(Guid.NewGuid());

        Assert.Throws<BankAccountAuthorizationException>(
            () => account.TransferOut(Booking, otherCharacter, isAuthorized: false, CreatePersonalAccount(), 10m));
    }

    [Fact]
    public void TransferOut_InsufficientBalance_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 10m);

        Assert.Throws<InsufficientBalanceException>(
            () => account.TransferOut(Booking, Owner, isAuthorized: true, CreatePersonalAccount(), 1000m));
    }

    [Fact]
    public void TransferOut_ToSameAccount_Throws()
    {
        var account = CreatePersonalAccount();
        account.Deposit(Booking, Owner, 100m);

        Assert.Throws<InvalidOperationException>(() => account.TransferOut(Booking, Owner, isAuthorized: true, account, 10m));
    }

    [Fact]
    public void Deposit_RecordsTheDepositorAndBooking()
    {
        var account = CreatePersonalAccount();
        var depositor = new CharacterId(Guid.NewGuid());

        var domainEvent = account.Deposit(Booking, depositor, 10m);

        Assert.Equal(depositor, domainEvent.CharacterId);
        Assert.Same(Booking, domainEvent.Booking);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("atm-1", true)]
    [InlineData("", false)]
    public void IsValidSource_AllowsNullOrOneTo128Characters(string? source, bool expected)
    {
        Assert.Equal(expected, ELifeRPG.Banking.Domain.Booking.IsValidSource(source));
        Assert.True(ELifeRPG.Banking.Domain.Booking.IsValidSource(new string('x', 128)));
        Assert.False(ELifeRPG.Banking.Domain.Booking.IsValidSource(new string('x', 129)));
    }

    [Fact]
    public void ReceiveTransfer_AddsAmount_NoFee()
    {
        var account = CreatePersonalAccount();
        var sourceId = new BankAccountId(Guid.NewGuid());

        var domainEvent = account.ReceiveTransfer(Booking, sourceId, 25m);

        Assert.Equal(sourceId, domainEvent.SourceBankAccountId);
        Assert.Equal(25m, account.Balance);
    }

    private static BankAccount Funded(decimal balance, decimal feeBase = 0.20m, decimal feeMultiplier = 0.02m, BankId? bankId = null)
    {
        var account = CreatePersonalAccount(feeBase, feeMultiplier, bankId);
        if (balance > 0)
        {
            account.ReceiveTransfer(Booking, new BankAccountId(Guid.NewGuid()), balance);
        }

        return account;
    }

    [Fact]
    public void CloseByTransfer_PaysOutTheLargestAmountTheBalanceCovers()
    {
        var account = Funded(1000m, feeBase: 1m, feeMultiplier: 0.01m);
        var target = CreatePersonalAccount(owner: new CharacterId(Guid.NewGuid()));

        var domainEvent = account.CloseByTransfer(Booking, Owner, isAuthorized: true, target);

        // 989.11 + fee(989.11) = 989.11 + 10.89 = 1000.00 exactly.
        Assert.Equal(989.11m, domainEvent.Amount);
        Assert.Equal(10.89m, domainEvent.Fee);
        Assert.Equal(target.Id, domainEvent.TargetBankAccountId);
        Assert.Equal(0m, account.Balance);
        Assert.True(account.IsClosed);
    }

    [Fact]
    public void CloseWithCash_RoundsThePayoutDownToWholeTolars()
    {
        var account = Funded(1000m, feeBase: 1m, feeMultiplier: 0.01m);

        var domainEvent = account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 100_000m);

        Assert.Equal(989m, domainEvent.Amount);
        Assert.Equal(11m, domainEvent.Fee);
        Assert.Null(domainEvent.TargetBankAccountId);
        Assert.Equal(0m, account.Balance);
        Assert.True(account.IsClosed);
    }

    [Fact]
    public void CloseByTransfer_TakesTheExtraCentARoundedDownFeeLeavesRoomFor()
    {
        // floor((0.21 − 0.20) / 1.02) is 0.00, but 0.01 + fee(0.01) = 0.01 + 0.20 still fits.
        var account = Funded(0.21m, feeBase: 0.20m, feeMultiplier: 0.02m);

        var domainEvent = account.CloseByTransfer(Booking, Owner, isAuthorized: true, CreatePersonalAccount(owner: new CharacterId(Guid.NewGuid())));

        Assert.Equal(0.01m, domainEvent.Amount);
        Assert.Equal(0.20m, domainEvent.Fee);
    }

    [Fact]
    public void Close_BalanceBelowTheBaseFee_PaysOutNothingAndTheFeeTakesTheRest()
    {
        var account = Funded(0.15m, feeBase: 0.20m);

        var domainEvent = account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 0m);

        Assert.Equal(0m, domainEvent.Amount);
        Assert.Equal(0.15m, domainEvent.Fee);
        Assert.Equal(0m, account.Balance);
    }

    [Fact]
    public void Close_ZeroBalance_ChargesNoFee()
    {
        var account = Funded(0m);

        var domainEvent = account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 0m);

        Assert.Equal(0m, domainEvent.Amount);
        Assert.Equal(0m, domainEvent.Fee);
        Assert.True(account.IsClosed);
    }

    [Fact]
    public void CloseByTransfer_ToOwnPersonalAccountAtSameBank_IsFree()
    {
        var bankId = new BankId(Guid.NewGuid());
        var account = Funded(123.45m, bankId: bankId);
        var target = CreatePersonalAccount(bankId: bankId);

        var domainEvent = account.CloseByTransfer(Booking, Owner, isAuthorized: true, target);

        Assert.Equal(123.45m, domainEvent.Amount);
        Assert.Equal(0m, domainEvent.Fee);
    }

    [Fact]
    public void CloseByTransfer_ToOwnPersonalAccountAtAnotherBank_ChargesTheFee()
    {
        var account = Funded(100m);
        var target = CreatePersonalAccount();

        var domainEvent = account.CloseByTransfer(Booking, Owner, isAuthorized: true, target);

        Assert.True(domainEvent.Fee > 0);
        Assert.Equal(100m, domainEvent.Amount + domainEvent.Fee);
    }

    [Fact]
    public void CloseWithCash_PayoutAboveMaximum_ThrowsAndChangesNothing()
    {
        var account = Funded(1000m, feeBase: 1m, feeMultiplier: 0.01m);

        Assert.Throws<PayoutAboveMaximumException>(() => account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 988m));
        Assert.Equal(1000m, account.Balance);
        Assert.False(account.IsClosed);
    }

    [Fact]
    public void Close_NegativeBalance_Throws()
    {
        // No booking can put an account in debt yet (the wealth tax, #170, will), so set the balance directly.
        var account = Funded(0m);
        account.GetType().GetProperty(nameof(BankAccount.Balance))!.SetValue(account, -5m);

        Assert.Throws<NegativeBalanceException>(() => account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 100m));
        Assert.False(account.IsClosed);
    }

    [Fact]
    public void Close_NotAuthorized_Throws()
    {
        var account = Funded(10m);

        Assert.Throws<BankAccountAuthorizationException>(() => account.CloseWithCash(Booking, Owner, isAuthorized: false, maxPayout: 100m));
    }

    [Fact]
    public void Close_CorporateAccount_Throws()
    {
        var account = CreateCorporateAccount();

        Assert.Throws<BankAccountAuthorizationException>(() => account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 100m));
    }

    [Fact]
    public void CloseByTransfer_ToItself_Throws()
    {
        var account = Funded(10m);

        Assert.Throws<InvalidOperationException>(() => account.CloseByTransfer(Booking, Owner, isAuthorized: true, account));
        Assert.False(account.IsClosed);
    }

    [Fact]
    public void CloseByTransfer_ToClosedTarget_ThrowsAndChangesNothing()
    {
        var account = Funded(10m);
        var target = Funded(0m);
        target.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 0m);

        Assert.Throws<BankAccountClosedException>(() => account.CloseByTransfer(Booking, Owner, isAuthorized: true, target));
        Assert.Equal(10m, account.Balance);
        Assert.False(account.IsClosed);
    }

    [Fact]
    public void ClosedAccount_RefusesEveryBooking()
    {
        var account = Funded(0m);
        account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 0m);
        var open = Funded(100m);

        Assert.Throws<BankAccountClosedException>(() => account.Deposit(Booking, Owner, 10m));
        Assert.Throws<BankAccountClosedException>(() => account.Withdraw(Booking, Owner, isAuthorized: true, 10m));
        Assert.Throws<BankAccountClosedException>(() => account.TransferOut(Booking, Owner, isAuthorized: true, open, 10m));
        Assert.Throws<BankAccountClosedException>(() => account.ReceiveTransfer(Booking, open.Id, 10m));
        Assert.Throws<BankAccountClosedException>(() => account.CloseWithCash(Booking, Owner, isAuthorized: true, maxPayout: 0m));
        Assert.Throws<BankAccountClosedException>(() => open.TransferOut(Booking, Owner, isAuthorized: true, account, 10m));
        Assert.Equal(100m, open.Balance);
    }
}
