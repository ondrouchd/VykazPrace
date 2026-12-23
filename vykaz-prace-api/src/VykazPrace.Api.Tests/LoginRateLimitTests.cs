using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class LoginRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Login_RejectsMoreThanTenAttemptsPerMinute()
    {
        using var client = factory.CreateClient();
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        for (var attempt = 0; attempt < 11; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
            request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
            request.Content = JsonContent.Create(new { username = "admin", password = "wrong" });
            using var response = await client.SendAsync(request);
            Assert.Equal(attempt < 10 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }
}
