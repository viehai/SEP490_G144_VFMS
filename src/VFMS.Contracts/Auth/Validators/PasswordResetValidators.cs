using FluentValidation;
using VFMS.Contracts.Common;

namespace VFMS.Contracts.Auth.Validators;

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator() => RuleFor(x => x.Email)
        .Cascade(CascadeMode.Stop)
        .NotEmpty().WithMessage("Email is required.")
        .EmailAddress().WithMessage("Invalid email format.")
        .MaximumLength(256).WithMessage("Email must not exceed 256 characters.");
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;
        PasswordPolicyRules.ApplyHexToken(RuleFor(x => x.Token), "The reset token is invalid.");
        PasswordPolicyRules.ApplyPassword(RuleFor(x => x.NewPassword));
        RuleFor(x => x.ConfirmPassword).NotEmpty().WithMessage("Confirm password is required.")
            .Equal(x => x.NewPassword)
            .WithMessage("Passwords do not match.");
    }
}
