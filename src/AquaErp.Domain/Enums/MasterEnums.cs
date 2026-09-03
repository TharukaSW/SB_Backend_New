namespace AquaErp.Domain.Enums;

/// <summary>
/// One Item master serves the whole plant; ItemType plus the IsProductionItem flag
/// decide which screens an item appears on and how it is costed.
/// </summary>
public enum ItemType
{
    RawMaterial = 1,
    Packaging = 2,
    FinishedGood = 3,
    Consumable = 4,
    Service = 5,
    Asset = 6
}

public enum SalaryType
{
    Monthly = 1,
    Daily = 2,
    Hourly = 3
}

public enum AttendanceStatus
{
    Present = 1,
    Absent = 2,
    HalfDay = 3,
    Leave = 4,
    Holiday = 5
}

public enum PaymentMethod
{
    Cash = 1,
    Cheque = 2,
    BankTransfer = 3,
    Card = 4,
    Credit = 5,
    Other = 9
}

public enum PartyType
{
    Supplier = 1,
    Customer = 2,
    Employee = 3,
    Other = 9
}

public enum SalaryComponentType
{
    Allowance = 1,
    Deduction = 2
}

public enum SalaryCalculationType
{
    FixedAmount = 1,
    PercentageOfBasic = 2,
    PercentageOfGross = 3
}
