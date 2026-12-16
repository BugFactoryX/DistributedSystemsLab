namespace DistributedSystemsLab.Orders.Communication;

internal sealed class InventoryClient(
    InventoryAvailability.InventoryAvailabilityClient grpc,
    IHttpClientFactory clients,
    IOptions<AvailabilityOptions> configured,
    TimeProvider clock)
{
    internal const string TokenClient = "inventory-token";

    public async Task<AvailabilityResult> ReadAsync(string sku, CancellationToken cancellationToken)
    {
        var options = configured.Value;
        var budget = TimeSpan.FromSeconds(options.BudgetSeconds);
        var deadline = clock.GetUtcNow().Add(budget).UtcDateTime;
        using var requestBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        requestBudget.CancelAfter(budget);

        try
        {
            using var client = clients.CreateClient(TokenClient);
            using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = options.ClientId,
                ["client_secret"] = options.ClientSecret,
                ["scope"] = LabBearer.ReadAvailability
            });
            using var token = await client.PostAsync(options.TokenEndpoint, credentials, requestBudget.Token);
            if (!token.IsSuccessStatusCode)
            {
                return new AvailabilityResult(AvailabilityOutcome.Unavailable);
            }

            var response = await token.Content.ReadFromJsonAsync<TokenResponse>(requestBudget.Token);
            if (string.IsNullOrWhiteSpace(response?.AccessToken))
            {
                return new AvailabilityResult(AvailabilityOutcome.Unavailable);
            }

            var headers = new Metadata { { "authorization", "Bearer " + response.AccessToken } };
            var result = await grpc.GetAvailabilityAsync(new AvailabilityRequest { Sku = sku }, headers, deadline,
                requestBudget.Token);
            return new AvailabilityResult(AvailabilityOutcome.Found, result.AvailableQuantity);
        }
        catch (RpcException) when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && requestBudget.IsCancellationRequested)
        {
            return new AvailabilityResult(AvailabilityOutcome.DeadlineExceeded);
        }
        catch (RpcException error)
        {
            return new AvailabilityResult(error.StatusCode switch
            {
                Grpc.Core.StatusCode.NotFound => AvailabilityOutcome.NotFound,
                Grpc.Core.StatusCode.DeadlineExceeded => AvailabilityOutcome.DeadlineExceeded,
                Grpc.Core.StatusCode.Cancelled when requestBudget.IsCancellationRequested => AvailabilityOutcome.DeadlineExceeded,
                _ => AvailabilityOutcome.Unavailable
            });
        }
        catch (HttpRequestException)
        {
            return new AvailabilityResult(AvailabilityOutcome.Unavailable);
        }
        catch (JsonException)
        {
            return new AvailabilityResult(AvailabilityOutcome.Unavailable);
        }
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
