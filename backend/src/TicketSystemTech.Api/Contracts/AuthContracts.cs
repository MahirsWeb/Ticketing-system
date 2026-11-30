using System.ComponentModel.DataAnnotations;

namespace TicketSystemTech.Api.Contracts;

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password
);

public record LoginResponse(
    bool RequiresPasswordChange,
    string? AccessToken,
    DateTime? ExpiresAtUtc,
    UserSummary? User
);

public record UserSummary(
    Guid Id,
    string FirstName,
    string LastName,
    string Email,
    string Role,
    Guid? CompanyId,
    string? PhoneNumber,
    bool PhoneNumberPrompted,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? SubBranchId,
    string? SubBranchName,
    List<UserBranchDto>? ExtraBranches = null // the other branches an employee works in (the one above is the main one)
);

public record SetNewPasswordRequest(
    [Required, EmailAddress] string Email,
    [Required] string TemporaryPassword,
    [Required, MinLength(8)] string NewPassword,
    [Required] string ConfirmNewPassword
);

public record VerifyEmailRequest(
    [Required] Guid UserId,
    [Required] string Token
);

public record ForgotPasswordRequest(
    [Required, EmailAddress] string Email
);

public record ResetPasswordRequest(
    [Required] Guid UserId,
    [Required] string Token,
    [Required, MinLength(8)] string NewPassword,
    [Required] string ConfirmNewPassword
);

public record SetLanguageRequest(string? Language);

/// <param name="Type">A name of <c>NotificationType</c>, e.g. "NewResponse".</param>
public record NotificationPreferenceItem(string Type, bool Email);

public record SetNotificationPreferencesRequest(List<NotificationPreferenceItem>? Preferences);

public record SetPhoneNumberRequest(
    [Required, Phone] string PhoneNumber
);
