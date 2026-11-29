using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Clinic.WebApiTests;

/// <summary>
/// Web API 端点契约与鉴权管线测试：
/// 健康检查匿名可访问、受保护端点未携带令牌必须 401、携带有效令牌可通过鉴权。
/// 数据库初始化被关闭，测试不依赖 PostgreSQL。
/// </summary>
public class ApiPipelineTests : IClassFixture<ClinicApiFactory>
{
    private readonly ClinicApiFactory _factory;

    public ApiPipelineTests(ClinicApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Health_ShouldBeAnonymousAndReturnOk()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ok", payload.GetProperty("status").GetString());
        Assert.Equal("clinic-api", payload.GetProperty("service").GetString());
    }

    [Fact]
    public async Task Patients_WithoutToken_ShouldReturnUnauthorized()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/patients");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Ping_WithoutToken_ShouldReturnUnauthorized()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/health/ping");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Ping_WithValidToken_ShouldReturnPong()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.CreateAccessToken());

        var response = await client.GetAsync("/api/health/ping");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("pong", payload.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Patients_WithValidToken_ShouldPassAuthorization()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", _factory.CreateAccessToken());

        var response = await client.GetAsync("/api/patients");

        // 鉴权通过后才会进入业务层；数据库未连接会返回 500，但不应再是 401/403
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Patients_WithMalformedToken_ShouldReturnUnauthorized()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");

        var response = await client.GetAsync("/api/patients");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
