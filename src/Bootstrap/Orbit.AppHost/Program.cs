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

var keycloak = builder.AddKeycloak("keycloak", 8080)
    .WithImage("quay.io/keycloak/keycloak", "26.0")
    .WithRealmImport("../../../infra/keycloak/orbit-realm.json")
    .WithDataVolume();

builder.AddProject<Projects.Orbit_Api>("orbit-api")
    .WithReference(orbitDb)
    .WithReference(rabbitmq)
    .WithReference(redis)
    .WithReference(keycloak)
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
    .WithReference(redis)
    .WithReference(keycloak)
    .WaitFor(redis)
    .WaitFor(keycloak);

await builder.Build().RunAsync();
