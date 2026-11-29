using FluentValidation;

namespace VFMS.Contracts.Announcements.Validators;

public sealed class AnnouncementRequestValidator : AbstractValidator<AnnouncementRequest>
{
    public const int MaxContentLength = 8000;

    public AnnouncementRequestValidator()
    {
        RuleFor(r => r.Title).NotEmpty().WithMessage("Nhập tiêu đề.")
            .MaximumLength(256).WithMessage("Tiêu đề tối đa 256 ký tự.");
        RuleFor(r => r.Content).NotEmpty().WithMessage("Nhập nội dung.")
            .MaximumLength(MaxContentLength).WithMessage($"Nội dung tối đa {MaxContentLength} ký tự.");
        RuleFor(r => r.Category).NotNull().WithMessage("Chọn danh mục.")
            .IsInEnum().WithMessage("Danh mục không hợp lệ.");
        RuleFor(r => r.TargetAudience).NotNull().WithMessage("Chọn đối tượng nhận.")
            .IsInEnum().WithMessage("Đối tượng nhận không hợp lệ.");
        RuleFor(r => r.ExpiresAt).NotNull().WithMessage("Chọn ngày hết hạn.");
        RuleFor(r => r.ImageUrl).MaximumLength(512).WithMessage("Liên kết ảnh tối đa 512 ký tự.")
            .Must(url => string.IsNullOrWhiteSpace(url) ||
                         (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("Liên kết ảnh phải là địa chỉ HTTPS hợp lệ.");
    }
}
