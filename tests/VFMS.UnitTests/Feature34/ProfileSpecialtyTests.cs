using System.Text.Json;
using VFMS.Contracts.Trainers;
using VFMS.Domain.Entities;

namespace VFMS.UnitTests.Feature34;

public sealed class ProfileSpecialtyTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ProfileUpdateNeedsANonblankChange(string? specialty)
    {
        Assert.False(new TrainerProfileValidator().Validate(new UpdateTrainerProfileRequest(Specialty: specialty)).IsValid);
    }

    [Fact]
    public void SpecializationHasTheSameLimitAsRecruitment()
    {
        Assert.False(new TrainerProfileValidator().Validate(new UpdateTrainerProfileRequest(Specialty: new string('a', 201))).IsValid);
    }

    [Fact]
    public async Task TrainerCanPublishSpecializationWithoutAnApprovalRequest()
    {
        var (service, repo) = TrainerKit.Build();
        TrainerKit.Roles(repo, ("pt", "PT"));
        var profile = new TrainerProfile { PTUserId = "pt", Specialty = "Strength", IsActive = true };
        repo.Returns("GetProfileByUserAsync", profile);
        var request = JsonSerializer.Deserialize<UpdateTrainerProfileRequest>("""{"Specialty":"  Mobility  "}""")!;

        var result = await service.Update(request, "pt", default);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal("Mobility", profile.Specialty);
        Assert.Empty(repo.Added.OfType<TrainerApplication>());
    }
}
