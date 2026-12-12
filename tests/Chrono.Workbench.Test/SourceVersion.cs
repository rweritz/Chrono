using System.Text;
using FluentAssertions;

namespace Chrono.Workbench.Test;

internal static class SourceVersion
{
    public static HttpRequestMessage Request(Guid seriesId, Guid baseVersionId, string operation,
        string? rows = null, Guid? restoredFromVersionId = null, Guid? key = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(operation), "operation" },
            { new StringContent(baseVersionId.ToString()), "baseVersionId" }
        };
        if (restoredFromVersionId is Guid restored)
            form.Add(new StringContent(restored.ToString()), "restoredFromVersionId");
        if (rows is not null)
        {
            form.Add(new StringContent("at"), "timestampColumn");
            form.Add(new StringContent("value"), "valueColumn");
            form.Add(new StringContent("at,value\n" + rows, Encoding.UTF8, "text/csv"), "file", "update.csv");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/series/{seriesId}/source-versions")
        {
            Content = form
        };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return request;
    }

    public static async Task<Guid> PublishAsync(HttpClient client, Guid seriesId, Guid baseVersionId,
        string operation, string? rows = null, Guid? restoredFromVersionId = null)
    {
        using var request = Request(seriesId, baseVersionId, operation, rows, restoredFromVersionId);
        var receipt = await ImportCsv.SubmitAsync(client, request);
        var attempt = await ImportCsv.WaitAsync(client, receipt);
        attempt.Status.Should().Be("Succeeded", "{0} should succeed. Diagnostic: {1}", operation, attempt.Detail);
        attempt.SeriesId.Should().Be(seriesId);
        return attempt.VersionId!.Value;
    }
}
