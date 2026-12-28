locals {
  apps = {
    api = {
      image        = "${var.container_registry_server}/orbit-api:${var.api_image_tag}"
      port         = 8080
      min_replicas = 3
      max_replicas = 20
      cpu_request  = "500m"
      mem_request  = "512Mi"
      cpu_limit    = "2000m"
      mem_limit    = "2Gi"
      otel_service = "orbit-api"
    }
    worker = {
      image        = "${var.container_registry_server}/orbit-worker:${var.worker_image_tag}"
      port         = 8080
      min_replicas = 2
      max_replicas = 10
      cpu_request  = "500m"
      mem_request  = "512Mi"
      cpu_limit    = "2000m"
      mem_limit    = "2Gi"
      otel_service = "orbit-worker"
    }
    bff = {
      image        = "${var.container_registry_server}/orbit-bff:${var.bff_image_tag}"
      port         = 8080
      min_replicas = 3
      max_replicas = 20
      cpu_request  = "250m"
      mem_request  = "256Mi"
      cpu_limit    = "1000m"
      mem_limit    = "1Gi"
      otel_service = "orbit-bff"
    }
  }
  app_secret_envs = {
    api    = { ConnectionStrings__orbit = "orbit-db-connection", ConnectionStrings__redis = "redis-connection", ConnectionStrings__rabbitmq = "rabbitmq-connection", ORBIT_ADMIN_API_CLIENT_SECRET = "orbit-admin-api-client-secret", Identity__Keycloak__AdminClientSecret = "orbit-admin-api-client-secret" }
    worker = { ConnectionStrings__orbit = "orbit-db-connection", ConnectionStrings__orbit-jobs = "orbit-jobs-db-connection", ConnectionStrings__redis = "redis-connection", ConnectionStrings__rabbitmq = "rabbitmq-connection" }
    bff    = { ConnectionStrings__redis = "redis-connection", ORBIT_BFF_CLIENT_SECRET = "orbit-bff-client-secret", Bff__Oidc__ClientSecret = "orbit-bff-client-secret" }
  }
  kv_secret_specs = {
    "orbit-prod"      = { secret_name = "orbit-app-secrets", objects = [["orbit-db-connection", "orbit-db-connection"], ["orbit-jobs-db-connection", "orbit-jobs-db-connection"], ["redis-connection", "redis-connection"], ["rabbitmq-connection", "rabbitmq-connection"], ["orbit-bff-client-secret", "orbit-bff-client-secret"], ["orbit-admin-api-client-secret", "orbit-admin-api-client-secret"], ["ORBIT_BFF_CLIENT_SECRET", "orbit-bff-client-secret"], ["ORBIT_ADMIN_API_CLIENT_SECRET", "orbit-admin-api-client-secret"], ["KC_DB_PASSWORD", "keycloak-db-password"]] }
    "orbit-messaging" = { secret_name = "orbit-rabbitmq-secrets", objects = [["RABBITMQ_ERLANG_COOKIE", "rabbitmq-erlang-cookie"], ["RABBITMQ_DEFAULT_PASS", "rabbitmq-default-pass"]] }
  }
}

resource "kubernetes_manifest" "kv_secrets" {
  for_each   = local.kv_secret_specs
  manifest   = { apiVersion = "secrets-store.csi.x-k8s.io/v1", kind = "SecretProviderClass", metadata = { name = "orbit-kv-secrets", namespace = each.key }, spec = { provider = "azure", parameters = { usePodIdentity = "false", clientID = var.workload_identity_client_id, keyvaultName = var.key_vault_name, tenantId = var.tenant_id, objects = yamlencode({ array = [for o in distinct([for p in each.value.objects : p[1]]) : yamlencode({ objectName = o, objectType = "secret" })] }) }, secretObjects = [{ secretName = each.value.secret_name, type = "Opaque", data = [for p in each.value.objects : { objectName = p[1], key = p[0] }] }] } }
  depends_on = [kubernetes_namespace_v1.prod, kubernetes_namespace_v1.messaging]
}

resource "kubernetes_namespace_v1" "prod" {
  metadata {
    name = "orbit-prod"
    labels = {
      "app.kubernetes.io/part-of" = "orbit-market"
    }
  }
}

resource "kubernetes_namespace_v1" "messaging" {
  metadata {
    name = "orbit-messaging"
    labels = {
      "app.kubernetes.io/part-of" = "orbit-market"
    }
  }
}

resource "kubernetes_service_account_v1" "workload" {
  metadata {
    name      = "orbit-workload-sa"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
    annotations = {
      "azure.workload.identity/client-id" = var.workload_identity_client_id
    }
  }
}

resource "kubernetes_service_account_v1" "rabbitmq" {
  metadata {
    name      = "rabbitmq-sa"
    namespace = kubernetes_namespace_v1.messaging.metadata[0].name
    annotations = {
      "azure.workload.identity/client-id" = var.workload_identity_client_id
    }
  }
}

resource "kubernetes_deployment_v1" "apps" {
  for_each = local.apps

  metadata {
    name      = "orbit-${each.key}"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
    labels = {
      app                           = "orbit-${each.key}"
      "azure.workload.identity/use" = "true"
    }
  }

  spec {
    replicas = each.value.min_replicas

    strategy {
      type = "RollingUpdate"
      rolling_update {
        max_unavailable = "0"
        max_surge       = "1"
      }
    }

    selector {
      match_labels = {
        app = "orbit-${each.key}"
      }
    }

    template {
      metadata {
        labels = {
          app                           = "orbit-${each.key}"
          "azure.workload.identity/use" = "true"
        }
        annotations = {
          "prometheus.io/scrape" = "true"
          "prometheus.io/port"   = tostring(each.value.port)
          "prometheus.io/path"   = "/metrics"
        }
      }

      spec {
        service_account_name = kubernetes_service_account_v1.workload.metadata[0].name

        topology_spread_constraint {
          max_skew           = 1
          topology_key       = "topology.kubernetes.io/zone"
          when_unsatisfiable = "ScheduleAnyway"
          label_selector {
            match_labels = {
              app = "orbit-${each.key}"
            }
          }
        }

        container {
          name  = each.key
          image = each.value.image

          port {
            container_port = each.value.port
          }

          env {
            name  = "ASPNETCORE_ENVIRONMENT"
            value = "Production"
          }
          env {
            name  = "OTEL_SERVICE_NAME"
            value = each.value.otel_service
          }
          env {
            name  = "Postgres__Host"
            value = var.postgres_fqdn
          }
          env {
            name  = "Redis__Host"
            value = "${var.redis_hostname}:${var.redis_ssl_port},ssl=True,abortConnect=False"
          }
          env {
            name  = "RabbitMQ__Host"
            value = "rabbitmq-client.${kubernetes_namespace_v1.messaging.metadata[0].name}.svc.cluster.local"
          }
          env {
            name  = "KeyVault__Name"
            value = var.key_vault_name
          }
          dynamic "env" {
            for_each = local.app_secret_envs[each.key]
            content {
              name = env.key
              value_from {
                secret_key_ref {
                  name = "orbit-app-secrets"
                  key  = env.value
                }
              }
            }
          }
          security_context {
            run_as_non_root            = true
            allow_privilege_escalation = false
            capabilities { drop = ["ALL"] }
          }

          resources {
            requests = {
              cpu    = each.value.cpu_request
              memory = each.value.mem_request
            }
            limits = {
              cpu    = each.value.cpu_limit
              memory = each.value.mem_limit
            }
          }

          readiness_probe {
            http_get {
              path = "/health/ready"
              port = each.value.port
            }
            initial_delay_seconds = 10
            period_seconds        = 5
          }

          liveness_probe {
            http_get {
              path = "/health/live"
              port = each.value.port
            }
            initial_delay_seconds = 20
            period_seconds        = 10
          }

          volume_mount {
            name       = "kv-secrets"
            mount_path = "/mnt/secrets-store"
            read_only  = true
          }
        }

        volume {
          name = "kv-secrets"
          csi {
            driver    = "secrets-store.csi.k8s.io"
            read_only = true
            volume_attributes = {
              secretProviderClass = "orbit-kv-secrets"
            }
          }
        }
      }
    }
  }
}

resource "kubernetes_service_v1" "apps" {
  for_each = local.apps

  metadata {
    name      = "orbit-${each.key}"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name

    annotations = each.key == "bff" ? { "service.beta.kubernetes.io/azure-load-balancer-internal" = "true", "service.beta.kubernetes.io/azure-load-balancer-internal-subnet" = var.ingress_subnet_name, "service.beta.kubernetes.io/azure-pls-create" = "true", "service.beta.kubernetes.io/azure-pls-name" = "pls-orbit-bff-${var.environment}" } : {}
  }

  spec {
    selector = {
      app = "orbit-${each.key}"
    }
    port {
      port        = 80
      target_port = each.value.port
    }
    type = each.key == "bff" ? "LoadBalancer" : "ClusterIP"
  }
}

resource "kubernetes_pod_disruption_budget_v1" "apps" {
  for_each = local.apps

  metadata {
    name      = "pdb-orbit-${each.key}"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
  }

  spec {
    min_available = "1"
    selector {
      match_labels = {
        app = "orbit-${each.key}"
      }
    }
  }
}

resource "kubernetes_horizontal_pod_autoscaler_v2" "apps" {
  for_each = local.apps

  metadata {
    name      = "hpa-orbit-${each.key}"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
  }

  spec {
    min_replicas = each.value.min_replicas
    max_replicas = each.value.max_replicas

    scale_target_ref {
      api_version = "apps/v1"
      kind        = "Deployment"
      name        = kubernetes_deployment_v1.apps[each.key].metadata[0].name
    }

    metric {
      type = "Resource"
      resource {
        name = "cpu"
        target {
          type                = "Utilization"
          average_utilization = 70
        }
      }
    }
  }
}

resource "kubernetes_config_map_v1" "keycloak_realm" {
  metadata {
    name      = "keycloak-orbit-realm"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
  }

  data = {
    "orbit-realm.json" = file("${path.module}/../../../keycloak/orbit-realm.json")
  }
}

resource "kubernetes_deployment_v1" "keycloak" {
  metadata {
    name      = "orbit-keycloak"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
    labels = {
      app                           = "orbit-keycloak"
      "azure.workload.identity/use" = "true"
    }
  }

  spec {
    replicas = 2

    strategy {
      type = "RollingUpdate"
      rolling_update {
        max_unavailable = "0"
        max_surge       = "1"
      }
    }

    selector {
      match_labels = {
        app = "orbit-keycloak"
      }
    }

    template {
      metadata {
        labels = {
          app                           = "orbit-keycloak"
          "azure.workload.identity/use" = "true"
        }
      }

      spec {
        service_account_name = kubernetes_service_account_v1.workload.metadata[0].name

        container {
          name  = "keycloak"
          image = var.keycloak_image
          args  = ["start", "--import-realm", "--optimized"]

          port {
            container_port = 8080
          }
          port { container_port = 9000 }

          env {
            name  = "KC_DB"
            value = "postgres"
          }
          env {
            name  = "KC_DB_URL"
            value = "jdbc:postgresql://${var.postgres_fqdn}:5432/keycloak?sslmode=require"
          }
          dynamic "env" {
            for_each = { KC_HEALTH_ENABLED = "true", ORBIT_WEBAUTHN_RP_ID = var.custom_domain_name, ORBIT_BFF_ORIGIN = "https://${var.custom_domain_name}", ORBIT_BFF_ORIGIN_HTTPS = "https://${var.custom_domain_name}", ORBIT_BFF_BACKCHANNEL_LOGOUT_URL = "http://orbit-bff.${kubernetes_namespace_v1.prod.metadata[0].name}.svc.cluster.local/bff/backchannel-logout", ORBIT_BFF_POST_LOGOUT_REDIRECT_URIS = "https://${var.custom_domain_name}/signout-callback-oidc" }
            content {
              name  = env.key
              value = env.value
            }
          }
          env_from {
            secret_ref { name = "orbit-app-secrets" }
          }
          resources {
            requests = { cpu = "500m", memory = "1Gi" }
            limits   = { cpu = "2000m", memory = "2Gi" }
          }
          security_context {
            run_as_non_root            = true
            run_as_user                = 1000
            allow_privilege_escalation = false
            capabilities { drop = ["ALL"] }
          }
          readiness_probe {
            http_get {
              path = "/health/ready"
              port = 9000
            }
            initial_delay_seconds = 20
          }
          liveness_probe {
            http_get {
              path = "/health/live"
              port = 9000
            }
            initial_delay_seconds = 30
          }

          volume_mount {
            name       = "realm"
            mount_path = "/opt/keycloak/data/import"
            read_only  = true
          }
          volume_mount {
            name       = "kv-secrets"
            mount_path = "/mnt/secrets-store"
            read_only  = true
          }
        }

        volume {
          name = "realm"
          config_map {
            name = kubernetes_config_map_v1.keycloak_realm.metadata[0].name
          }
        }

        volume {
          name = "kv-secrets"
          csi {
            driver    = "secrets-store.csi.k8s.io"
            read_only = true
            volume_attributes = {
              secretProviderClass = "orbit-kv-secrets"
            }
          }
        }
      }
    }
  }
}

resource "kubernetes_service_v1" "keycloak" {
  metadata {
    name      = "orbit-keycloak"
    namespace = kubernetes_namespace_v1.prod.metadata[0].name
  }

  spec {
    selector = {
      app = "orbit-keycloak"
    }
    port {
      port        = 8080
      target_port = 8080
    }
  }
}

resource "kubernetes_config_map_v1" "rabbitmq_config" {
  metadata {
    name      = "rabbitmq-config"
    namespace = kubernetes_namespace_v1.messaging.metadata[0].name
  }

  data = {
    "enabled_plugins" = "[rabbitmq_management,rabbitmq_prometheus,rabbitmq_peer_discovery_k8s].\n"
    "rabbitmq.conf"   = <<-EOT
      default_queue_type = quorum
      cluster_formation.peer_discovery_backend = rabbit_peer_discovery_k8s
      cluster_formation.k8s.host = kubernetes.default.svc.cluster.local
      cluster_formation.k8s.address_type = hostname
      cluster_formation.k8s.service_name = rabbitmq-headless
      cluster_formation.node_cleanup.only_log_warning = true
      cluster_partition_handling = pause_minority
      prometheus.tcp.port = 15692
    EOT
  }
}

resource "kubernetes_service_v1" "rabbitmq_headless" {
  metadata {
    name      = "rabbitmq-headless"
    namespace = kubernetes_namespace_v1.messaging.metadata[0].name
  }

  spec {
    cluster_ip                  = "None"
    publish_not_ready_addresses = true
    selector = {
      app = "orbit-rabbitmq"
    }
    port {
      name = "amqp"
      port = 5672
    }
    port {
      name = "epmd"
      port = 4369
    }
  }
}

resource "kubernetes_service_v1" "rabbitmq_client" {
  metadata {
    name      = "rabbitmq-client"
    namespace = kubernetes_namespace_v1.messaging.metadata[0].name
  }

  spec {
    selector = {
      app = "orbit-rabbitmq"
    }
    port {
      name = "amqp"
      port = 5672
    }
    port {
      name = "metrics"
      port = 15692
    }
  }
}

resource "kubernetes_stateful_set_v1" "rabbitmq" {
  metadata {
    name      = "orbit-rabbitmq"
    namespace = kubernetes_namespace_v1.messaging.metadata[0].name
  }

  spec {
    replicas              = 3
    service_name          = kubernetes_service_v1.rabbitmq_headless.metadata[0].name
    pod_management_policy = "Parallel"

    selector {
      match_labels = {
        app = "orbit-rabbitmq"
      }
    }

    template {
      metadata {
        labels = {
          app                           = "orbit-rabbitmq"
          "azure.workload.identity/use" = "true"
        }
        annotations = {
          "prometheus.io/scrape" = "true"
          "prometheus.io/port"   = "15692"
        }
      }

      spec {
        service_account_name = kubernetes_service_account_v1.rabbitmq.metadata[0].name
        security_context { fs_group = 999 }

        node_selector = {
          "orbit.market/pool" = "messaging"
        }

        toleration {
          key      = "orbit.market/messaging"
          operator = "Equal"
          value    = "true"
          effect   = "NoSchedule"
        }

        topology_spread_constraint {
          max_skew           = 1
          topology_key       = "topology.kubernetes.io/zone"
          when_unsatisfiable = "DoNotSchedule"
          label_selector {
            match_labels = {
              app = "orbit-rabbitmq"
            }
          }
        }

        container {
          name  = "rabbitmq"
          image = var.rabbitmq_image

          port {
            name           = "amqp"
            container_port = 5672
          }
          port {
            name           = "metrics"
            container_port = 15692
          }

          env {
            name  = "RABBITMQ_USE_LONGNAME"
            value = "true"
          }
          env {
            name = "MY_POD_NAME"
            value_from {
              field_ref {
                field_path = "metadata.name"
              }
            }
          }
          env {
            name  = "RABBITMQ_NODENAME"
            value = "rabbit@$(MY_POD_NAME).rabbitmq-headless.${kubernetes_namespace_v1.messaging.metadata[0].name}.svc.cluster.local"
          }
          env_from {
            secret_ref { name = "orbit-rabbitmq-secrets" }
          }
          resources {
            requests = { cpu = "500m", memory = "1Gi" }
            limits   = { cpu = "2000m", memory = "2Gi" }
          }
          security_context {
            run_as_non_root            = true
            run_as_user                = 999
            allow_privilege_escalation = false
            capabilities { drop = ["ALL"] }
          }
          readiness_probe {
            exec { command = ["rabbitmq-diagnostics", "-q", "check_running"] }
            initial_delay_seconds = 20
          }
          liveness_probe {
            exec { command = ["rabbitmq-diagnostics", "-q", "ping"] }
            initial_delay_seconds = 30
          }

          volume_mount {
            name       = "config"
            mount_path = "/etc/rabbitmq"
          }
          volume_mount {
            name       = "data"
            mount_path = "/var/lib/rabbitmq"
          }
          volume_mount {
            name       = "kv-secrets"
            mount_path = "/mnt/secrets-store"
            read_only  = true
          }
        }

        volume {
          name = "config"
          config_map {
            name = kubernetes_config_map_v1.rabbitmq_config.metadata[0].name
          }
        }

        volume {
          name = "kv-secrets"
          csi {
            driver    = "secrets-store.csi.k8s.io"
            read_only = true
            volume_attributes = {
              secretProviderClass = "orbit-kv-secrets"
            }
          }
        }
      }
    }

    volume_claim_template {
      metadata {
        name = "data"
      }
      spec {
        access_modes       = ["ReadWriteOnce"]
        storage_class_name = "managed-csi-premium"
        resources {
          requests = {
            storage = "50Gi"
          }
        }
      }
    }
  }
}
