using System.Net.Http.Headers;
using System.Net.Http.Json;
using Decorex.Api.Controllers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Domain.Enums;

namespace Decorex.Tests;
internal static class MediaFixture
{
    internal static async Task<Guid> UploadImageAsync(HttpClient client, MediaAccessScope scope, Guid? resourceId = null)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aWZkAAAAASUVORK5CYII="));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "test-image.png");
        form.Add(new StringContent(scope.ToString()), "scope");
        if (resourceId.HasValue) form.Add(new StringContent(resourceId.Value.ToString()), "relatedEntityId");
        var response = await client.PostAsync("/api/v1/media", form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MediaAssetDto>(new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } }))!.Id;
    }
}
