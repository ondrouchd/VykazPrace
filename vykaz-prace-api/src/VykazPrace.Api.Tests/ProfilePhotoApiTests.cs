using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using VykazPrace.Api;

namespace VykazPrace.Tests;

[Trait("Category", "Integration")]
[Collection("API")]
public sealed class ProfilePhotoApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADUlEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");

    [Fact]
    public async Task ProfilePhoto_IsPrivateValidatedReplaceableAndRemovable()
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/auth/photo")).StatusCode);

        using var admin = factory.CreateClient();
        await ApiTests.Login(admin, "admin", ApiFactory.Password);
        var userResponse = await Send(admin, HttpMethod.Post, "/api/admin/users",
            new { username = "photo-worker", displayName = "Fotografický pracovník", password = ApiFactory.Password });
        Assert.Equal(HttpStatusCode.Created, userResponse.StatusCode);

        using var worker = factory.CreateClient();
        await ApiTests.Login(worker, "photo-worker", ApiFactory.Password);
        var noPhoto = await worker.GetAsync("/api/auth/photo");
        Assert.Equal(HttpStatusCode.NotFound, noPhoto.StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(worker, new byte[] { 1, 2, 3 }, "image/png")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(worker, Png, "image/jpeg")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,
            (await Upload(worker, new byte[ProfilePhotoValidator.MaxRequestBytes], "image/png")).StatusCode);

        var saved = await Upload(worker, Png, "image/png");
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        var photo = await worker.GetAsync("/api/auth/photo");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/png", photo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await photo.Content.ReadAsByteArrayAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await Send(worker, HttpMethod.Delete, "/api/auth/photo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await worker.GetAsync("/api/auth/photo")).StatusCode);
    }

    private static async Task<HttpResponseMessage> Upload(HttpClient client, byte[] bytes, string contentType)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/auth/photo");
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        using var form = new MultipartFormDataContent();
        var photo = new ByteArrayContent(bytes);
        photo.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(photo, "photo", "profile.png");
        request.Content = form;
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }
}
