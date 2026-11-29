using Clinic.Api.Controllers;
using Clinic.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Clinic.WebApiTests;

/// <summary>控制器单元测试：验证参数分支与返回契约（不依赖宿主与数据库）。</summary>
public class PatientControllerTests
{
    private static PatientDto CreatePatient() => new(
        1, "张三", "男", new DateOnly(1990, 1, 1), "13800001111",
        null, null, null, 70m, 36.5m, 120, 80, 72);

    [Fact]
    public async Task Search_WithFullPhone_ShouldUsePhoneLookup()
    {
        var service = new Mock<IPatientService>();
        service.Setup(s => s.FindByPhoneAsync("13800001111", It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreatePatient());
        var controller = new PatientController(service.Object);

        var result = await controller.Search("13800001111", CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<IReadOnlyList<PatientDto>>(ok.Value);
        Assert.Single(list);
        service.Verify(s => s.SearchByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Search_WithPhoneButNoMatch_ShouldReturnEmptyList()
    {
        var service = new Mock<IPatientService>();
        service.Setup(s => s.FindByPhoneAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PatientDto?)null);
        var controller = new PatientController(service.Object);

        var result = await controller.Search("13800009999", CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<IReadOnlyList<PatientDto>>(ok.Value);
        Assert.Empty(list);
    }

    [Fact]
    public async Task Search_WithBlankKeyword_ShouldReturnEmptyWithoutQuery()
    {
        var service = new Mock<IPatientService>();
        var controller = new PatientController(service.Object);

        var result = await controller.Search("   ", CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<PatientDto>>(ok.Value));
        service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Search_ByName_ShouldDelegateToNameSearch()
    {
        var service = new Mock<IPatientService>();
        service.Setup(s => s.SearchByNameAsync("张", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PatientDto> { CreatePatient() });
        var controller = new PatientController(service.Object);

        var result = await controller.Search("张", CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<PatientDto>>(ok.Value));
    }
}
