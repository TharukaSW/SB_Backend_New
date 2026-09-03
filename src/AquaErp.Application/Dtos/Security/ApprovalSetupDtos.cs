namespace AquaErp.Application.Dtos.Security;

public record ApprovalLevelDto(
    long Id,
    string Code,
    string Name,
    string? Description,
    bool IsActive);

public record SaveApprovalLevelRequest(
    string Code,
    string Name,
    string? Description,
    bool IsActive);

/// <summary>
/// The approval chain configured for one transaction type. Several rows mean several
/// signatures, taken in SeqNo order.
/// </summary>
public record TransactionApprovalDto(
    int TransactionType,
    string TransactionName,
    IReadOnlyList<TransactionApprovalStepDto> Steps);

public record TransactionApprovalStepDto(
    long Id,
    long ApprovalLevelId,
    string ApprovalLevelName,
    int SeqNo,
    bool IsMandatory,
    decimal MinimumAmount,
    bool IsActive);

public record SaveTransactionApprovalRequest(
    int TransactionType,
    IReadOnlyList<ApprovalStepEntry> Steps);

public record ApprovalStepEntry(
    long ApprovalLevelId,
    int SeqNo,
    bool IsMandatory,
    decimal MinimumAmount,
    bool IsActive);

public record SaveUserApprovalLevelsRequest(IReadOnlyList<UserApprovalLevelEntry> Levels);

public record UserApprovalLevelEntry(int TransactionType, long ApprovalLevelId, bool IsActive);

public record ApprovalActionRequest(string? Remarks);

/// <summary>Name and code of every transaction type, so the setup screens can list them.</summary>
public record TransactionTypeDto(int Value, string Code, string Name, bool SupportsApproval);
