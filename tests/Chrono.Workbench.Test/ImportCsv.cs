using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;

namespace Chrono.Workbench.Test;

internal static class ImportCsv
{
    internal sealed record Receipt(Guid AttemptId, string StatusUrl);
    internal sealed record Attempt(Guid AttemptId, string Status, Guid? SeriesId, Guid? VersionId, string? Detail);

    public static async Task<(Guid SeriesId, Guid VersionId)> PublishAsync(
        HttpClient client, string displayName, string rows, string period = "Hour", string unit = "kW")
    {
        using HttpRequestMessage request = Request(displayName, rows, Guid.NewGuid(), period, unit);
        Receipt receipt = await SubmitAsync(client, request);
        Attempt attempt = await WaitAsync(client, receipt);
        attempt.Status.Should().Be("Succeeded", "the import should succeed. Diagnostic: {0}", attempt.Detail);
        return (attempt.SeriesId!.Value, attempt.VersionId!.Value);
    }

    public static HttpRequestMessage Request(
        string displayName, string rows, Guid key, string period = "Hour", string unit = "kW",
        string? alignment = null, string header = "private_timestamp,private_value")
    {
        alignment ??= period == "NonStandard" ? "Unrestricted" : "UTC";
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/series/imports")
        {
            Content = new MultipartFormDataContent
            {
                { new StringContent(displayName), "displayName" },
                { new StringContent(unit), "unit" },
                { new StringContent(period), "period" },
                { new StringContent(alignment), "alignment" },
                { new StringContent("private_timestamp"), "timestampColumn" },
                { new StringContent("private_value"), "valueColumn" },
                { new StringContent(header + "\n" + rows, Encoding.UTF8, "text/csv"), "file", "private_input.csv" }
            }
        };
        request.Headers.Add("Idempotency-Key", key.ToString());
        return request;
    }

    public static async Task<Receipt> SubmitAsync(HttpClient client, HttpRequestMessage request)
    {
        using HttpResponseMessage response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, "the server returned {0}",
            await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Receipt>())!;
    }

    public static async Task<Attempt> WaitAsync(HttpClient client, Receipt receipt)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            Attempt attempt = (await client.GetFromJsonAsync<Attempt>(receipt.StatusUrl, timeout.Token))!;
            attempt.AttemptId.Should().Be(receipt.AttemptId);
            if (attempt.Status != "Running")
            {
                return attempt;
            }
            await Task.Delay(25, timeout.Token);
        }
    }
}
