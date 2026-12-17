// Passes the assistant's requests on to the API of GenHTTP Lambda.
//
// Nothing is kept here: the editor key of a new lambda goes back to the
// browser that asked for it and is neither logged nor stored.

using System.Net.Http;

public record NewLambda(string PublicKey, bool AcceptedTerms);

public record KeyAnswer(string PublicKey, bool Valid, bool Available, string Reason, string Address);

public record CreatedLambda(string PublicKey, string PrivateKey, string Address, string Editor);

public record CreateBody(string PublicKey, bool AcceptedTerms, string View);

public static class LambdaApi
{
    private const string Server = "https://genhttp.dev";

    private static readonly HttpClient Client = new()
    {
        BaseAddress = new Uri(Server + "/api/v1/"),
        Timeout = TimeSpan.FromSeconds(30),
        DefaultRequestHeaders = { { "User-Agent", "genhttp-pages-assistant" } }
    };

    public static async Task<KeyAnswer> CheckAsync(string key)
    {
        var wanted = (key ?? string.Empty).Trim().ToLowerInvariant();

        using var response = await Client.GetAsync("keys/" + Uri.EscapeDataString(wanted));

        var answer = await Read(response);

        var publicKey = answer["publicKey"] is { } k ? k.AsString() : wanted;

        return new KeyAnswer(
            publicKey,
            answer["valid"]?.AsBoolean() == true,
            answer["available"]?.AsBoolean() == true,
            answer["reason"]?.AsString(),
            $"https://{publicKey}.genhttp.run/");
    }

    public static async Task<CreatedLambda> CreateAsync(NewLambda request)
    {
        if (request is null || !request.AcceptedTerms)
        {
            throw new ProviderException(ResponseStatus.BadRequest, "Accept the terms of GenHTTP Lambda to create a lambda.");
        }

        var body = new CreateBody(string.IsNullOrWhiteSpace(request.PublicKey) ? null : request.PublicKey.Trim().ToLowerInvariant(), true, "Full");

        using var content = new StringContent(Serializer.Json.Serialize(body), Encoding.UTF8, "application/json");

        using var response = await Client.PostAsync("lambdas", content);

        var created = await Read(response);

        var privateKey = Text(created, "privateKey");

        return new CreatedLambda(Text(created, "publicKey"), privateKey, Text(created, "address"), EditorOf(privateKey));
    }

    /// <summary>The lambda an editor key opens - which proves the key is somebody's.</summary>
    public static async Task<CreatedLambda> ReadAsync(string privateKey)
    {
        using var response = await Client.GetAsync("lambdas/" + Uri.EscapeDataString(privateKey));

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new ProviderException(ResponseStatus.BadRequest, "That editor key does not open a lambda.");
        }

        var lambda = await Read(response);

        return new CreatedLambda(Text(lambda, "publicKey"), privateKey, Text(lambda, "address"), EditorOf(privateKey));
    }

    public static string EditorOf(string privateKey) => Server + "/editor/" + privateKey;

    private static string Text(JsonData json, string name)
        => json[name]?.AsString();

    /// <summary>
    /// The answer of the platform, or its complaint as ours.
    /// </summary>
    private static async Task<JsonData> Read(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();

        JsonData json;

        try
        {
            json = Serializer.Json.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        }
        catch (Exception)
        {
            throw new ProviderException(ResponseStatus.BadGateway, "GenHTTP Lambda answered with something that is not JSON. Try again in a moment.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var message = json["message"] is { } m ? m.AsString() : response.ReasonPhrase;

            var status = (int)response.StatusCode is >= 400 and < 500 ? (ResponseStatus)(int)response.StatusCode : ResponseStatus.BadGateway;

            throw new ProviderException(status, message ?? "GenHTTP Lambda refused the request.");
        }

        return json;
    }
}
