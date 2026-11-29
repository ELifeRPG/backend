using ELifeRPG.Banking.Domain.Events;
using ELifeRPG.Banking.Domain.Exceptions;

namespace ELifeRPG.Banking.Domain;

public class BankAccount
{
    public BankAccountId Id { get; private set; }

    public BankId BankId { get; private set; }

    public BankAccountType Type { get; private set; }

    public CharacterId? OwnerCharacterId { get; private set; }

    public CompanyId? OwnerCompanyId { get; private set; }

    public string Number { get; private set; } = string.Empty;

    public decimal Balance { get; private set; }

    /// <summary>
    /// Snapshotted from the Bank's condition at the moment the account was opened — matches the
    /// legacy app's BankAccount.BankCondition, which is fixed to the bank's first condition at
    /// open time and never re-read from the bank afterward.
    /// </summary>
    public decimal TransactionFeeBase { get; private set; }

    public decimal TransactionFeeMultiplier { get; private set; }

    /// <summary>A closed account refuses every booking, incoming transfers included, and keeps its ledger.</summary>
    public bool IsClosed { get; private set; }

    public static BankAccount Create(BankAccountOpened domainEvent)
    {
        var account = new BankAccount();
        account.Apply(domainEvent);
        return account;
    }

    /// <summary>Anyone may deposit cash into any account; actingCharacterId is recorded for the ledger, not checked.</summary>
    public BankAccountDeposited Deposit(Booking booking, CharacterId actingCharacterId, decimal amount)
    {
        EnsureOpen();
        EnsureValidAmount(amount);

        var domainEvent = new BankAccountDeposited(Id, amount, CalculateFee(amount), actingCharacterId, booking);
        Apply(domainEvent);
        return domainEvent;
    }

    /// <summary>
    /// isAuthorized is resolved by the caller (Banking.Application), not this aggregate: for a
    /// Personal account it's "does actingCharacterId own this account"; for a Corporate account
    /// it's "is actingCharacterId a company member with ManageFinances permission" — the latter
    /// requires a cross-module query into Companies, which Domain may never do. actingCharacterId
    /// itself is always recorded on the resulting event for audit purposes, regardless of ownership
    /// type. See ARCHITECTURE.md §9e.
    /// </summary>
    public BankAccountWithdrawn Withdraw(Booking booking, CharacterId actingCharacterId, bool isAuthorized, decimal amount)
    {
        EnsureOpen();
        EnsureAuthorized(isAuthorized);
        EnsureValidAmount(amount);

        var fee = CalculateFee(amount);
        EnsureSufficientBalance(amount, fee);

        var domainEvent = new BankAccountWithdrawn(Id, amount, fee, actingCharacterId, booking);
        Apply(domainEvent);
        return domainEvent;
    }

    /// <summary>
    /// Takes the target aggregate rather than its id because the fee depends on it: moving money
    /// between two personal accounts of the same character at the same bank is free (#188).
    /// </summary>
    public BankAccountTransferredOut TransferOut(Booking booking, CharacterId actingCharacterId, bool isAuthorized, BankAccount target, decimal amount)
    {
        EnsureOpen();
        EnsureAuthorized(isAuthorized);
        EnsureValidAmount(amount);

        if (target.Id == Id)
        {
            throw new InvalidOperationException("Can not transfer to the same bank account.");
        }

        target.EnsureOpen();

        var fee = IsSameOwnerPersonalAccountAtSameBank(target) ? 0m : CalculateFee(amount);
        EnsureSufficientBalance(amount, fee);

        var domainEvent = new BankAccountTransferredOut(Id, target.Id, amount, fee, actingCharacterId, booking);
        Apply(domainEvent);
        return domainEvent;
    }

    /// <summary>
    /// Applied to the *target* account of a transfer — no fee is charged to the receiving side,
    /// matching the legacy app's booking split (fees only ever land on the initiating account).
    /// Takes the same booking as the source's TransferOut, so both legs share one transaction id.
    /// </summary>
    public BankAccountTransferredIn ReceiveTransfer(Booking booking, BankAccountId sourceBankAccountId, decimal amount)
    {
        EnsureOpen();
        var domainEvent = new BankAccountTransferredIn(Id, sourceBankAccountId, amount, booking);
        Apply(domainEvent);
        return domainEvent;
    }

    /// <summary>
    /// Closes the account and transfers what is left to <paramref name="target"/>, at this bank or any
    /// other. The payout is the balance minus the fee, see <see cref="CalculateClosingPayout"/>; moving it
    /// to a personal account of the same owner at the same bank is free, like a plain transfer (#188).
    /// The caller applies <see cref="ReceiveTransfer"/> to the target when the payout is above zero.
    /// </summary>
    public BankAccountClosed CloseByTransfer(Booking booking, CharacterId actingCharacterId, bool isAuthorized, BankAccount target)
    {
        EnsureCanClose(isAuthorized);

        if (target.Id == Id)
        {
            throw new InvalidOperationException("Can not transfer to the same bank account.");
        }

        target.EnsureOpen();

        var (payout, fee) = IsSameOwnerPersonalAccountAtSameBank(target)
            ? (Balance, 0m)
            : CalculateClosingPayout(step: 0.01m);

        var domainEvent = new BankAccountClosed(Id, payout, fee, target.Id, actingCharacterId, booking);
        Apply(domainEvent);
        return domainEvent;
    }

    /// <summary>
    /// Closes the account and pays what is left out as cash. Cash only exists in whole tolars, so the
    /// payout is rounded down to one and the cents go into the fee. Refused when the payout is above
    /// <paramref name="maxPayout"/>, the most cash the game server can hand over right now.
    /// </summary>
    public BankAccountClosed CloseWithCash(Booking booking, CharacterId actingCharacterId, bool isAuthorized, decimal maxPayout)
    {
        EnsureCanClose(isAuthorized);

        var (payout, fee) = CalculateClosingPayout(step: 1m);
        if (payout > maxPayout)
        {
            throw new PayoutAboveMaximumException("The cash payout is above the maximum the game server can hand over.");
        }

        var domainEvent = new BankAccountClosed(Id, payout, fee, null, actingCharacterId, booking);
        Apply(domainEvent);
        return domainEvent;
    }

    public void Apply(BankAccountOpened domainEvent)
    {
        Id = domainEvent.Id;
        BankId = domainEvent.BankId;
        Type = domainEvent.Type;
        OwnerCharacterId = domainEvent.OwnerCharacterId;
        OwnerCompanyId = domainEvent.OwnerCompanyId;
        Number = domainEvent.Number;
        TransactionFeeBase = domainEvent.TransactionFeeBase;
        TransactionFeeMultiplier = domainEvent.TransactionFeeMultiplier;
    }

    public void Apply(BankAccountDeposited domainEvent) => Balance += domainEvent.Amount - domainEvent.Fee;

    public void Apply(BankAccountWithdrawn domainEvent) => Balance -= domainEvent.Amount + domainEvent.Fee;

    public void Apply(BankAccountTransferredOut domainEvent) => Balance -= domainEvent.Amount + domainEvent.Fee;

    public void Apply(BankAccountTransferredIn domainEvent) => Balance += domainEvent.Amount;

    public void Apply(BankAccountClosed domainEvent)
    {
        Balance -= domainEvent.Amount + domainEvent.Fee;
        IsClosed = true;
    }

    private void EnsureOpen()
    {
        if (IsClosed)
        {
            throw new BankAccountClosedException("The bank account is closed.");
        }
    }

    /// <summary>Only personal accounts, for now; company accounts follow with ManageFinances.</summary>
    private void EnsureCanClose(bool isAuthorized)
    {
        EnsureOpen();
        EnsureAuthorized(isAuthorized && Type == BankAccountType.Personal);

        if (Balance < 0)
        {
            throw new NegativeBalanceException("An account with a negative balance can not be closed until the debt is settled.");
        }
    }

    /// <summary>
    /// The largest payout, in multiples of <paramref name="step"/>, whose fee the balance still covers: the
    /// most the owner could have withdrawn or transferred in one booking. Whatever is left goes into the
    /// fee, so the account always ends at exactly zero. A zero balance pays out nothing and charges nothing;
    /// a balance below the base fee pays out nothing and the fee takes what is left.
    /// </summary>
    private (decimal Payout, decimal Fee) CalculateClosingPayout(decimal step)
    {
        if (Balance == 0)
        {
            return (0m, 0m);
        }

        // Before rounding, payout + base + payout × multiplier ≤ balance. payout + CalculateFee(payout) is that
        // sum rounded to whole cents, and rounding can't carry it past a balance that is itself in whole
        // cents, so the fee is always covered. Rounding the fee down can let one more step fit, never two:
        // each step adds at least a cent and rounding moves the sum by at most half of one.
        var payout = Math.Max(0m, FloorTo((Balance - TransactionFeeBase) / (1 + TransactionFeeMultiplier), step));
        if (payout + step + CalculateFee(payout + step) <= Balance)
        {
            payout += step;
        }

        return (payout, Balance - payout);
    }

    private static decimal FloorTo(decimal value, decimal step) => decimal.Floor(value / step) * step;

    private static void EnsureAuthorized(bool isAuthorized)
    {
        if (!isAuthorized)
        {
            throw new BankAccountAuthorizationException("Character is not authorized to transact on this bank account.");
        }
    }

    private void EnsureSufficientBalance(decimal amount, decimal fee)
    {
        if (Balance < amount + fee)
        {
            throw new InsufficientBalanceException("Can not withdraw money due to low account balance.");
        }
    }

    /// <summary>
    /// Backstop only: the Application handlers reject an invalid amount as a 400 before it gets here.
    /// </summary>
    private static void EnsureValidAmount(decimal amount)
    {
        if (!Money.IsValidAmount(amount))
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Amount must be positive and in whole cents.");
        }
    }

    /// <summary>Rounded to whole cents at booking time, using the rule documented on <see cref="Money"/>.</summary>
    private bool IsSameOwnerPersonalAccountAtSameBank(BankAccount other) =>
        Type == BankAccountType.Personal
        && other.Type == BankAccountType.Personal
        && OwnerCharacterId is not null
        && OwnerCharacterId == other.OwnerCharacterId
        && BankId == other.BankId;

    private decimal CalculateFee(decimal amount) => Money.RoundToCents(TransactionFeeBase + (amount * TransactionFeeMultiplier));
}
