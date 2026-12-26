var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres")
    .WithImage("postgres", "18")
    .WithDataVolume();

var orbitDb = postgres.AddDatabase("orbit");
var orbitJobsDb = postgres.AddDatabase("orbit-jobs", databaseName: "orbit_jobs");

var rabbitmq = builder.AddRabbitMQ("rabbitmq")
    .WithManagementPlugin()
    .WithDataVolume();

var redis = builder.AddRedis("redis")
    .WithDataVolume();

var bffClientSecret = builder.AddParameter("orbit-bff-client-secret", secret: true);
var adminApiClientSecret = builder.AddParameter("orbit-admin-api-client-secret", secret: true);
var impersonationSigningSecret = builder.AddParameter("orbit-impersonation-signing-secret", secret: true);

var keycloak = builder.AddKeycloak("keycloak", 8080)
    .WithImage("quay.io/keycloak/keycloak", "26.0")
    .WithEnvironment("ORBIT_BFF_CLIENT_SECRET", bffClientSecret)
    .WithEnvironment("ORBIT_ADMIN_API_CLIENT_SECRET", adminApiClientSecret)
    .WithRealmImport("../../../infra/keycloak/orbit-realm.json")
    .WithDataVolume();

var orbitApi = builder.AddProject<Projects.Orbit_Api>("orbit-api")
    .WithReference(orbitDb)
    .WithReference(rabbitmq)
    .WithReference(redis)
    .WithReference(keycloak)
    .WithEnvironment("Identity__Keycloak__BaseUrl", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}"))
    .WithEnvironment("Identity__Keycloak__RequireHttpsMetadata", "false")
    .WithEnvironment("Identity__Keycloak__AdminClientId", "orbit-admin-api")
    .WithEnvironment("Identity__Keycloak__AdminClientSecret", adminApiClientSecret)
    .WithEnvironment("Security__Impersonation__SigningSecret", impersonationSigningSecret)
    .WaitFor(orbitDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis)
    .WaitFor(keycloak);

builder.AddProject<Projects.Orbit_Worker>("orbit-worker")
    .WithReference(orbitDb)
    .WithReference(orbitJobsDb)
    .WithReference(rabbitmq)
    .WithReference(redis)
    .WaitFor(orbitDb)
    .WaitFor(orbitJobsDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis);

builder.AddProject<Projects.Orbit_Bff>("orbit-bff")
    .WithReference(orbitApi)
    .WithReference(redis)
    .WithReference(keycloak)
    .WithEnvironment("Bff__Oidc__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/orbit"))
    .WithEnvironment("Bff__Oidc__ClientSecret", bffClientSecret)
    .WithEnvironment("Bff__Oidc__RequireHttpsMetadata", "false")
    .WithEnvironment("Bff__Impersonation__SigningSecret", impersonationSigningSecret)
    .WaitFor(orbitApi)
    .WaitFor(redis)
    .WaitFor(keycloak);

await builder.Build().RunAsync();
