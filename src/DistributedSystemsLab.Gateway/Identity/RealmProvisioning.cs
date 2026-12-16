namespace DistributedSystemsLab.Gateway.Identity;

internal static class RealmProvisioning
{
    private const string Realm = "distributed-systems-lab";
    private const string Section = "Provisioning";
    private const string ManagedAttribute = "dsl.managed";
    private const string LearnerGroup = "lab-managed-learners";
    private const string RealmProvisioner = "lab-realm-provisioner";
    private const string BootstrapProvisioner = "lab-bootstrap-provisioner";
    private const int BootstrapRequired = 42;

    public static async Task<int> RunAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        var internalIssuer = configuration[$"{Section}:Address"];
        if (!Uri.TryCreate(internalIssuer, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("The identity provisioning origin must use HTTPS.");
        }

        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false };
        using var client = new HttpClient(handler) { BaseAddress = address };
        var provisionerSecret = Require(configuration, "ProvisionerSecret");
        var administrator = await AuthenticateAsync(client, "master", BootstrapProvisioner,
            Require(configuration, "BootstrapSecret"), cancellationToken);
        if (administrator is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", administrator);
            await InstallRealmProvisionerAsync(client, provisionerSecret, cancellationToken);
            client.DefaultRequestHeaders.Authorization = null;
        }

        var provisioner = await AuthenticateAsync(client, Realm, RealmProvisioner, provisionerSecret, cancellationToken);
        if (provisioner is null)
        {
            return BootstrapRequired;
        }

        // Keycloak restricts protocol mapper creation to realm administrators. The retained provisioner validates those mappings.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", administrator ?? provisioner);
        var canInstallMappings = administrator is not null;
        var read = await EnsureScopeAsync(client, LabBearer.ReadOrders, LabBearer.OrdersAudience, canInstallMappings, cancellationToken);
        var write = await EnsureScopeAsync(client, LabBearer.WriteOrders, LabBearer.OrdersAudience, canInstallMappings, cancellationToken);
        var availability = await EnsureScopeAsync(client, LabBearer.ReadAvailability, LabBearer.InventoryAudience, canInstallMappings, cancellationToken);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", provisioner);
        var scopes = await ListAsync(client, "/admin/realms/" + Realm + "/client-scopes", cancellationToken);
        var basic = RequireId(Find(scopes, "name", "basic"));

        await EnsureClientAsync(client, "lab-orders", Require(configuration, "OrdersAutomation"), [basic, read, write], cancellationToken);
        await EnsureClientAsync(client, "lab-orders-other", Require(configuration, "OtherAutomation"), [basic, read, write], cancellationToken);
        await EnsureClientAsync(client, "lab-orders-read", Require(configuration, "ReadAutomation"), [basic, read], cancellationToken);
        await EnsureClientAsync(client, "lab-orders-expiry", Require(configuration, "ExpiryAutomation"), [basic, read], cancellationToken, lifetime: "2");
        await EnsureClientAsync(client, "lab-orders-service", Require(configuration, "OrdersService"), [basic, availability], cancellationToken);
        await EnsureClientAsync(client, "lab-inventory-probe", Require(configuration, "InventoryProbe"), [basic, availability], cancellationToken);
        await EnsureClientAsync(client, "lab-interactive", null, [basic, read, write], cancellationToken);
        await EnsureLearnerAsync(client, Require(configuration, "LearnerPassword"), cancellationToken);
        if (administrator is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", administrator);
            const string clients = "/admin/realms/master/clients";
            var bootstrap = Find(await ListAsync(client, $"{clients}?clientId={BootstrapProvisioner}", cancellationToken),
                "clientId", BootstrapProvisioner);
            using var removed = await client.DeleteAsync($"{clients}/{RequireId(bootstrap)}", cancellationToken);
            EnsureSuccess(removed, "remove the temporary master bootstrap client");
        }

        return 0;
    }

    private static async Task<string?> AuthenticateAsync(
        HttpClient client, string realm, string clientId, string secret, CancellationToken cancellationToken)
    {
        using var signIn = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["grant_type"] = "client_credentials",
            ["client_secret"] = secret,
            ["scope"] = "kc-admin-api"
        });
        using var response = await client.PostAsync($"/realms/{realm}/protocol/openid-connect/token", signIn, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
        {
            var failure = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
            if (failure?["error"]?.GetValue<string>() is "invalid_client" or "unauthorized_client")
            {
                return null;
            }
        }

        EnsureSuccess(response, "authenticate the local realm provisioner");
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        return body?["access_token"]?.GetValue<string>()
            ?? throw new InvalidOperationException("The local realm provisioner did not receive an access token.");
    }

    private static async Task InstallRealmProvisionerAsync(
        HttpClient client, string secret, CancellationToken cancellationToken)
    {
        const string realmRoot = "/admin/realms/" + Realm;
        var scopes = await ListAsync(client, realmRoot + "/client-scopes", cancellationToken);
        var basic = RequireId(Find(scopes, "name", "basic"));
        var rolesScope = RequireId(Find(scopes, "name", "roles"));
        var adminScope = RequireId(Find(scopes, "name", "kc-admin-api"));
        var clientId = await EnsureClientAsync(client, RealmProvisioner, secret, [basic, rolesScope, adminScope], cancellationToken);

        using var account = await client.GetAsync($"{realmRoot}/clients/{clientId}/service-account-user", cancellationToken);
        EnsureSuccess(account, "identify the realm service account");
        var user = RequireId(await account.Content.ReadFromJsonAsync<JsonObject>(cancellationToken));
        var managers = await ListAsync(client, realmRoot + "/clients?clientId=realm-management", cancellationToken);
        var management = RequireId(Find(managers, "clientId", "realm-management"));
        var roles = await ListAsync(client, $"{realmRoot}/clients/{management}/roles", cancellationToken);
        var grant = new JsonArray();
        foreach (var name in new[] { "manage-clients", "manage-users", "view-realm" })
        {
            grant.Add(Find(roles, "name", name)?.DeepClone()
                ?? throw new InvalidOperationException("A scoped realm administration role is missing."));
        }

        using var assigned = await client.PostAsJsonAsync($"{realmRoot}/users/{user}/role-mappings/clients/{management}",
            grant, cancellationToken);
        EnsureSuccess(assigned, "assign limited permissions to the lab realm provisioner");
    }

    private static async Task<string> EnsureScopeAsync(
        HttpClient client, string name, string audience, bool canInstallMappings, CancellationToken cancellationToken)
    {
        const string endpoint = "/admin/realms/" + Realm + "/client-scopes";
        var records = await ListAsync(client, endpoint, cancellationToken);
        var record = Find(records, "name", name);
        if (record is null && canInstallMappings)
        {
            var definition = new JsonObject
            {
                ["name"] = name,
                ["protocol"] = "openid-connect",
                ["attributes"] = new JsonObject { ["include.in.token.scope"] = "true", [ManagedAttribute] = "true" },
                ["protocolMappers"] = new JsonArray(new JsonObject
                {
                    ["name"] = "access-token-audience",
                    ["protocol"] = "openid-connect",
                    ["protocolMapper"] = "oidc-audience-mapper",
                    ["config"] = new JsonObject
                    {
                        ["included.custom.audience"] = audience,
                        ["access.token.claim"] = "true",
                        ["id.token.claim"] = "false",
                        ["introspection.token.claim"] = "true"
                    }
                })
            };
            using var created = await client.PostAsJsonAsync(endpoint, definition, cancellationToken);
            EnsureSuccess(created, "create a lab client scope");
            record = Find(await ListAsync(client, endpoint, cancellationToken), "name", name);
        }

        var id = ManagedId(record);
        using var details = await client.GetAsync($"{endpoint}/{id}", cancellationToken);
        EnsureSuccess(details, "inspect a managed lab scope");
        var current = await details.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        var mapper = (current?["protocolMappers"] as JsonArray)?.SingleOrDefault();
        if (current?["protocol"]?.GetValue<string>() != "openid-connect" ||
            current["attributes"]?["include.in.token.scope"]?.GetValue<string>() != "true" ||
            mapper?["protocolMapper"]?.GetValue<string>() != "oidc-audience-mapper" ||
            mapper["config"]?["included.custom.audience"]?.GetValue<string>() != audience ||
            mapper["config"]?["access.token.claim"]?.GetValue<string>() != "true" ||
            mapper["config"]?["id.token.claim"]?.GetValue<string>() != "false")
        {
            throw new InvalidOperationException("A managed lab scope has incompatible token mapping.");
        }

        return id;
    }

    private static async Task<string> EnsureClientAsync(
        HttpClient client, string name, string? secret, string[] allowedScopes, CancellationToken cancellationToken,
        string? lifetime = null)
    {
        const string endpoint = "/admin/realms/" + Realm + "/clients";
        const string callback = "http://127.0.0.1:49152/callback";
        var query = endpoint + "?clientId=" + Uri.EscapeDataString(name);
        var record = Find(await ListAsync(client, query, cancellationToken), "clientId", name);
        var publicClient = secret is null;
        if (record is null)
        {
            var attributes = new JsonObject { [ManagedAttribute] = "true" };
            if (lifetime is not null)
            {
                attributes["access.token.lifespan"] = lifetime;
            }
            var definition = new JsonObject
            {
                ["clientId"] = name,
                ["enabled"] = true,
                ["protocol"] = "openid-connect",
                ["publicClient"] = publicClient,
                ["standardFlowEnabled"] = publicClient,
                ["implicitFlowEnabled"] = false,
                ["directAccessGrantsEnabled"] = false,
                ["serviceAccountsEnabled"] = !publicClient,
                ["defaultClientScopes"] = new JsonArray(),
                ["optionalClientScopes"] = new JsonArray(),
                ["attributes"] = attributes
            };

            if (publicClient)
            {
                attributes["pkce.code.challenge.method"] = "S256";
                definition["redirectUris"] = new JsonArray(callback);
            }
            else
            {
                definition["secret"] = secret;
                definition["clientAuthenticatorType"] = "client-secret";
            }

            using var created = await client.PostAsJsonAsync(endpoint, definition, cancellationToken);
            EnsureSuccess(created, "create a lab OAuth client");
            record = Find(await ListAsync(client, query, cancellationToken), "clientId", name);
        }

        var clientId = ManagedId(record);
        if (record?["enabled"]?.GetValue<bool>() != true ||
            record["protocol"]?.GetValue<string>() != "openid-connect" ||
            Flag(record, "publicClient") != publicClient ||
            Flag(record, "standardFlowEnabled") != publicClient ||
            Flag(record, "serviceAccountsEnabled") == publicClient ||
            Flag(record, "directAccessGrantsEnabled") || Flag(record, "implicitFlowEnabled") ||
            record["protocolMappers"] is JsonArray { Count: > 0 } ||
            record["attributes"]?["access.token.lifespan"]?.GetValue<string>() != lifetime)
        {
            throw new InvalidOperationException("A managed lab OAuth client has incompatible flow settings.");
        }

        if (publicClient && (record["attributes"]?["pkce.code.challenge.method"]?.GetValue<string>() != "S256" ||
            record["redirectUris"] is not JsonArray { Count: 1 } redirects || redirects[0]?.GetValue<string>() != callback))
        {
            throw new InvalidOperationException("A managed interactive client has incompatible PKCE settings.");
        }

        await ReconcileScopesAsync(client, $"{endpoint}/{clientId}/optional-client-scopes", [], cancellationToken);
        await ReconcileScopesAsync(client, $"{endpoint}/{clientId}/default-client-scopes", allowedScopes, cancellationToken);
        return clientId;
    }

    private static bool Flag(JsonNode record, string name)
    {
        return record[name]?.GetValue<bool>() == true;
    }

    private static async Task ReconcileScopesAsync(
        HttpClient client, string path, string[] allowed, CancellationToken cancellationToken)
    {
        var current = (await ListAsync(client, path, cancellationToken)).Select(RequireId).ToArray();
        foreach (var unexpected in current.Except(allowed, StringComparer.Ordinal))
        {
            using var removed = await client.DeleteAsync($"{path}/{unexpected}", cancellationToken);
            EnsureSuccess(removed, "remove a stale lab client scope");
        }

        foreach (var missing in allowed.Except(current, StringComparer.Ordinal))
        {
            using var assigned = await client.PutAsync($"{path}/{missing}",
                content: null, cancellationToken);
            EnsureSuccess(assigned, "assign a lab client scope");
        }
    }

    private static async Task EnsureLearnerAsync(HttpClient client, string password, CancellationToken cancellationToken)
    {
        const string endpoint = "/admin/realms/" + Realm + "/users";
        const string username = "lab-learner";
        var groupId = await EnsureLearnerGroupAsync(client, cancellationToken);
        var query = endpoint + "?username=" + username + "&exact=true";
        var record = Find(await ListAsync(client, query, cancellationToken), "username", username);
        if (record is not null)
        {
            var groups = await ListAsync(client, $"{endpoint}/{RequireId(record)}/groups", cancellationToken);
            if (Find(groups, "id", groupId) is null || !Flag(record, "enabled"))
            {
                throw new InvalidOperationException("The interactive learner is not an active lab-managed user.");
            }

            return;
        }

        var definition = new JsonObject
        {
            ["username"] = username,
            ["enabled"] = true,
            ["firstName"] = "Lab",
            ["lastName"] = "Learner",
            ["email"] = "learner@lab.invalid",
            ["emailVerified"] = true,
            ["groups"] = new JsonArray("/" + LearnerGroup),
            ["credentials"] = new JsonArray(new JsonObject
            {
                ["type"] = "password",
                ["value"] = password,
                ["temporary"] = false
            })
        };
        using var created = await client.PostAsJsonAsync(endpoint, definition, cancellationToken);
        EnsureSuccess(created, "create the synthetic interactive learner");
    }

    private static async Task<string> EnsureLearnerGroupAsync(HttpClient client, CancellationToken cancellationToken)
    {
        const string endpoint = "/admin/realms/" + Realm + "/groups";
        const string path = "/" + LearnerGroup;
        var query = endpoint + "?search=" + LearnerGroup + "&exact=true&briefRepresentation=false&populateHierarchy=false";
        var group = Find(await ListAsync(client, query, cancellationToken), "path", path);
        if (group is null)
        {
            using var created = await client.PostAsJsonAsync(endpoint, new JsonObject
            {
                ["name"] = LearnerGroup,
                ["attributes"] = new JsonObject { [ManagedAttribute] = new JsonArray("true") }
            }, cancellationToken);
            EnsureSuccess(created, "create the synthetic learner group");
            group = Find(await ListAsync(client, query, cancellationToken), "path", path);
        }

        if (group?["attributes"]?[ManagedAttribute] is not JsonArray { Count: 1 } marker ||
            marker[0]?.GetValue<string>() != "true")
        {
            throw new InvalidOperationException("The synthetic learner group is owned outside the lab.");
        }

        return RequireId(group);
    }

    private static async Task<JsonArray> ListAsync(HttpClient client, string endpoint, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(endpoint, cancellationToken);
        EnsureSuccess(response, "read the lab realm");
        return await response.Content.ReadFromJsonAsync<JsonArray>(cancellationToken)
            ?? throw new InvalidOperationException("Unexpected lab realm response.");
    }

    private static JsonNode? Find(JsonArray records, string field, string name)
    {
        return records.SingleOrDefault(record => record?[field]?.GetValue<string>() == name);
    }

    private static string ManagedId(JsonNode? record)
    {
        if (record?["attributes"]?[ManagedAttribute]?.GetValue<string>() != "true")
        {
            throw new InvalidOperationException("A configured lab identity resource is missing or owned outside the lab.");
        }

        return RequireId(record);
    }

    private static string RequireId(JsonNode? record)
    {
        var id = record?["id"]?.GetValue<string>();
        return Guid.TryParse(id, out _) ? id : throw new InvalidOperationException("A lab realm record has no valid identifier.");
    }

    private static string Require(IConfiguration configuration, string name)
    {
        return configuration[$"{Section}:{name}"]
            ?? throw new InvalidOperationException($"Missing lab provisioning setting {name}.");
    }

    private static void EnsureSuccess(HttpResponseMessage response, string operation)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Could not {operation}. Keycloak returned {(int)response.StatusCode}.");
        }
    }
}
