<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { Plus, RefreshCw, ArrowLeft, Copy } from "@lucide/vue";
import {
  serversApi,
  accessKeysApi,
  usersApi,
  healthApi,
  apiKeysApi,
  operationsApi,
} from "../api";
import { getApiConfig, ApiError } from "../api/client";
import { useSession } from "../stores/session";
import { useToast } from "../composables/toast";
import ConfirmDialog from "../components/ConfirmDialog.vue";
import ToastStack from "../components/ToastStack.vue";
import type {
  Server,
  AccessKey,
  User,
  ApiKeyMetadata,
  ServerInfo,
  EventLog,
  KeyArchive,
} from "../types/api";
const route = useRoute(),
  router = useRouter(),
  session = useSession(),
  toast = useToast(),
  part = computed(() => route.path.split("/").filter(Boolean)),
  page = computed(() =>
    part.value.length > 1
      ? (
          {
            servers: "server-detail",
            "access-keys": "key-detail",
            users: "user-detail",
          } as Record<string, string>
        )[part.value[0]] || part.value[0]
      : part.value[0] || "dashboard",
  ),
  id = computed(() => part.value[1] || "");
const loading = ref(false),
  error = ref(""),
  servers = ref<Server[]>([]),
  keys = ref<AccessKey[]>([]),
  users = ref<User[]>([]),
  apiKeys = ref<ApiKeyMetadata[]>([]),
  logs = ref<EventLog[]>([]),
  archives = ref<KeyArchive[]>([]),
  archiveJson = ref(""),
  serverInfo = ref<ServerInfo | null>(null),
  key = ref<AccessKey | null>(null),
  user = ref<User | null>(null),
  selectedServerId = ref(""),
  assigned = ref<AccessKey[]>([]),
  apiState = ref("Unknown"),
  dbState = ref("Unknown"),
  form = ref<Record<string, string>>({}),
  modal = ref(""),
  dialog = ref<{
    title: string;
    message: string;
    action: () => Promise<unknown>;
  } | null>(null),
  once = ref("");
const cfg = getApiConfig();
const owners = ref<Record<string, string>>({});
const date = (v: string | null | undefined) =>
  v
    ? new Intl.DateTimeFormat(undefined, { dateStyle: "medium" }).format(
        new Date(v),
      )
    : "—";
function bytes(n: number | null | undefined) {
  if (n == null) return "Unlimited";
  if (n < 1000) return `${n} B`;
  let x = n / 1000,
    i = 0,
    u = ["KB", "MB", "GB", "TB"];
  while (x >= 1000 && i < 3) {
    x /= 1000;
    i++;
  }
  return `${x < 10 ? x.toFixed(1) : Math.round(x)} ${u[i]}`;
}
function host(u: string) {
  try {
    return new URL(u).host;
  } catch {
    return u;
  }
}
async function load() {
  loading.value = true;
  error.value = "";
  try {
    session.initialize();
    if (page.value !== "settings" && !session.configured)
      throw new ApiError(
        401,
        "Configure the Central API URL and Management API Key in Settings.",
      );
    if (
      [
        "dashboard",
        "servers",
        "server-detail",
        "access-keys",
        "key-detail",
        "user-detail",
      ].includes(page.value)
    )
      servers.value = await serversApi.list();
    if (
      [
        "dashboard",
        "access-keys",
        "key-detail",
        "users",
        "user-detail",
      ].includes(page.value)
    )
      keys.value =
        ["dashboard", "key-detail", "user-detail"].includes(page.value)
          ? (
              await Promise.all(
                servers.value.map((s) => accessKeysApi.list(s.id)),
              )
            ).flat()
          : page.value === "access-keys" && selectedServerId.value
            ? await accessKeysApi.list(selectedServerId.value)
            : [];
    if (page.value === "dashboard")
      await Promise.all(servers.value.map((s) => serversApi.sync(s.id)));
    if (page.value === "access-keys" && selectedServerId.value)
      await serversApi.sync(selectedServerId.value);
    if (page.value === "server-detail") await serversApi.sync(id.value);
    if (page.value === "key-detail") {
      const syncServerId = keys.value.find((k) => k.id === id.value)?.outlineServerId;
      if (syncServerId) await serversApi.sync(syncServerId);
    }
    if (page.value === "dashboard")
      keys.value = (
        await Promise.all(servers.value.map((s) => accessKeysApi.list(s.id)))
      ).flat();
    if (page.value === "access-keys" && selectedServerId.value)
      keys.value = await accessKeysApi.list(selectedServerId.value);
    if (page.value === "key-detail")
      keys.value = (
        await Promise.all(servers.value.map((s) => accessKeysApi.list(s.id)))
      ).flat();
    if (
      [
        "dashboard",
        "users",
        "user-detail",
        "access-keys",
        "key-detail",
      ].includes(page.value)
    )
      users.value = await usersApi.list();
    if (
      ["dashboard", "access-keys", "key-detail", "users"].includes(page.value)
    ) {
      const lists = await Promise.all(
        users.value.map((u) => usersApi.keys(u.id)),
      );
      owners.value = {};
      lists.forEach((list, index) =>
        list.forEach((k) => (owners.value[k.id] = users.value[index].id)),
      );
    }
    if (page.value === "server-detail") {
      try {
        serverInfo.value = await serversApi.info(id.value);
      } catch {
        serverInfo.value = null;
      }
    }
    if (page.value === "key-detail")
      key.value = keys.value.find((k) => k.id === id.value) || null;
    if (page.value === "user-detail") {
      user.value = await usersApi.get(id.value);
      assigned.value = await usersApi.keys(id.value);
    }
    if (page.value === "operations" && session.configured) {
      [logs.value, archives.value] = await Promise.all([
        operationsApi.logs(),
        operationsApi.archives(),
      ]);
    }
    if (page.value === "settings" && session.configured) {
      try {
        apiKeys.value = await apiKeysApi.list();
      } catch {
        apiKeys.value = [];
      }
    }
    if (page.value === "dashboard") {
      let [a, d] = await Promise.allSettled([
        healthApi.api(),
        healthApi.database(),
      ]);
      apiState.value = a.status === "fulfilled" ? "Online" : "Unavailable";
      dbState.value = d.status === "fulfilled" ? "Online" : "Unavailable";
      session.markConnected(a.status === "fulfilled");
    }
  } catch (e) {
    error.value =
      e instanceof Error ? e.message : "Unable to load Central API data.";
    if ((e as ApiError).status === 401) session.markConnected(false);
  } finally {
    loading.value = false;
  }
}
onMounted(load);
watch([page, id], () => {
  if (session.configured) load();
});
watch(selectedServerId, () => {
  keys.value = [];
  owners.value = {};
  if (page.value === "access-keys" && selectedServerId.value) load();
});
function usagePercent(k: AccessKey) {
  if (!k.dataLimitBytes || k.dataLimitBytes <= 0) return 0;
  return Math.min(100, Math.max(0, (k.bytesTransferred / k.dataLimitBytes) * 100));
}
async function viewArchive(id: string) {
  archiveJson.value = await operationsApi.archiveView(id);
}
async function downloadArchive(id: string) {
  const content = await operationsApi.archiveView(id);
  const url = URL.createObjectURL(new Blob([content], { type: "application/json" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = `access-key-${id}.json`;
  link.click();
  URL.revokeObjectURL(url);
}
function open(m: string) {
  modal.value = m;
  form.value = {};
}
function ask(title: string, message: string, action: () => Promise<unknown>) {
  dialog.value = { title, message, action };
}
async function confirm() {
  let d = dialog.value;
  dialog.value = null;
  if (!d) return;
  try {
    await d.action();
    toast.show("Action completed.");
    await load();
  } catch (e) {
    toast.show(e instanceof Error ? e.message : "Request failed.", true);
  }
}
async function save() {
  if (loading.value) return;
  loading.value = true;
  try {
    if (modal.value === "server")
      await serversApi.create({
        name: form.value.name,
        serverUrl: form.value.url,
        managementApiKey: form.value.secret,
        certificateSha256: form.value.pin || null,
      });
    else if (modal.value === "credential")
      await serversApi.credential(id.value, {
        managementApiKey: form.value.secret,
        certificateSha256: form.value.pin || null,
      });
    else if (modal.value === "key")
      await accessKeysApi.create(form.value.serverId, {
        name: form.value.name,
        expiresAt: form.value.expires
          ? new Date(form.value.expires).toISOString()
          : null,
        dataLimitBytes: form.value.limit ? Number(form.value.limit) : null,
      });
    else if (modal.value === "assign" && user.value)
      await usersApi.assign(user.value.id, form.value.keyId);
    else if (modal.value === "user")
      await usersApi.create({
        externalId: form.value.externalId,
        displayName: form.value.name || null,
      });
    else if (modal.value === "limit" && key.value)
      await accessKeysApi.limit(
        key.value.outlineServerId,
        key.value.id,
        form.value.limit ? Number(form.value.limit) : null,
      );
    else if (modal.value === "expiration" && key.value)
      await accessKeysApi.expiration(
        key.value.outlineServerId,
        key.value.id,
        form.value.expires ? new Date(form.value.expires).toISOString() : null,
      );
    else if (modal.value === "api-key") {
      once.value = (await apiKeysApi.create(form.value.name)).apiKey;
      modal.value = "once";
      return;
    }
    modal.value = "";
    toast.show("Saved successfully.");
    await load();
  } catch (e) {
    toast.show(e instanceof Error ? e.message : "Request failed.", true);
  } finally {
    loading.value = false;
  }
}
async function check() {
  try {
    await healthApi.api();
    session.markConnected(true);
    toast.show("Central API is reachable.");
    await load();
  } catch {
    toast.show("Connection failed; check URL and key.", true);
  }
}
function assign() {
  if (user.value) {
    form.value = {};
    modal.value = "assign";
  }
}
async function copy() {
  if (key.value?.accessUrl) {
    await navigator.clipboard.writeText(key.value.accessUrl);
    toast.show("Access URL copied.");
  }
}
async function copyOnce() {
  await navigator.clipboard.writeText(once.value);
  once.value = "";
  modal.value = "";
  toast.show("Copied and cleared.");
}
</script>
<template>
  <div v-if="loading" class="loading">Loading live data…</div>
  <div v-else-if="error" class="panel error-panel">
    <h2>Could not load data</h2>
    <p>{{ error }}</p>
    <button class="button" @click="load"><RefreshCw :size="15" /> Retry</button>
  </div>
  <template v-else-if="page === 'dashboard'"
    ><div class="toolbar">
      <span>Live Central and Outline state</span>
      <button class="button" :disabled="loading" @click="load">
        <RefreshCw :size="15" /> Refresh
      </button>
    </div>
    <div class="health-grid">
      <article class="health-card">
        Central API <b>{{ apiState }}</b>
      </article>
      <article class="health-card">
        Database <b>{{ dbState }}</b>
      </article>
    </div>
    <div class="stat-grid">
      <article>
        Outline servers<b>{{ servers.length }}</b
        ><small>{{ servers.filter((x) => x.isActive).length }} active</small>
      </article>
      <article>
        Active access keys<b>{{ keys.filter((x) => x.isActive).length }}</b
        ><small>{{ keys.length }} total</small>
      </article>
      <article>
        Users<b>{{ users.length }}</b
        ><small>{{ users.filter((x) => x.isActive).length }} active</small>
      </article>
    </div>
    <h2>Access key state</h2>
    <div v-if="keys.length" class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Server</th>
            <th>Status</th>
            <th>Usage / limit</th>
            <th>Expires</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="k in keys.slice(0, 6)" :key="k.id">
            <td>
              <RouterLink :to="`/access-keys/${k.id}`">{{ k.name }}</RouterLink>
            </td>
            <td>{{ servers.find((s) => s.id === k.outlineServerId)?.name }}</td>
            <td>{{ k.isActive ? "Active" : "Inactive" }}</td>
            <td>
              {{ bytes(k.bytesTransferred) }} / {{ bytes(k.dataLimitBytes) }}
            </td>
            <td>{{ date(k.expiresAt) }}</td>
          </tr>
        </tbody>
      </table>
    </div>
    <p v-else>No access keys registered.</p></template
  >
  <template v-else-if="page === 'servers'"
    ><div class="toolbar">
      <span>Registered Outline servers</span
      ><button class="button primary" @click="open('server')">
        <Plus :size="15" /> Add Server
      </button>
    </div>
    <div v-if="servers.length" class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Host</th>
            <th>Status</th>
            <th>Created</th>
            <th>Actions</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="s in servers" :key="s.id">
            <td>
              <RouterLink :to="`/servers/${s.id}`">{{ s.name }}</RouterLink>
            </td>
            <td>{{ host(s.serverUrl) }}</td>
            <td>{{ s.isActive ? "Active" : "Inactive" }}</td>
            <td>{{ date(s.createdAt) }}</td>
            <td>
              <RouterLink class="button small" :to="`/servers/${s.id}`"
                >View</RouterLink
              >
              <button
                class="button small"
                @click="
                  ask(
                    s.isActive ? 'Deactivate server' : 'Activate server',
                    s.isActive
                      ? 'Central API operations will stop for this server.'
                      : 'This server becomes available for operations.',
                    () =>
                      s.isActive
                        ? serversApi.deactivate(s.id)
                        : serversApi.activate(s.id),
                  )
                "
              >
                {{ s.isActive ? "Deactivate" : "Activate" }}
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <p v-else>
      No Outline servers yet.
      <button class="text-link" @click="open('server')">
        Add your first server
      </button>
    </p></template
  >
  <template v-else-if="page === 'server-detail'"
    ><button class="back" @click="router.push('/servers')">
      <ArrowLeft :size="15" /> Servers
    </button>
    <div class="detail-grid">
      <section class="panel">
        <h2>Overview</h2>
        <dl>
          <dt>Name</dt>
          <dd>{{ servers.find((s) => s.id === id)?.name }}</dd>
          <dt>Status</dt>
          <dd>
            {{
              servers.find((s) => s.id === id)?.isActive ? "Active" : "Inactive"
            }}
          </dd>
          <dt>Endpoint host</dt>
          <dd>{{ host(servers.find((s) => s.id === id)?.serverUrl || "") }}</dd>
          <dt>Created</dt>
          <dd>{{ date(servers.find((s) => s.id === id)?.createdAt) }}</dd>
        </dl>
        <button class="button" @click="open('credential')">
          Update Credential
        </button>
        <button class="button" @click="load">Server Info</button>
      </section>
      <section class="panel">
        <h2>Outline information</h2>
        <dl>
          <dt>Name</dt>
          <dd>{{ serverInfo?.name || "Unavailable" }}</dd>
          <dt>Version</dt>
          <dd>{{ serverInfo?.version || "—" }}</dd>
          <dt>Server ID</dt>
          <dd>{{ serverInfo?.serverId || "—" }}</dd>
          <dt>Key port</dt>
          <dd>{{ serverInfo?.portForNewAccessKeys ?? "—" }}</dd>
        </dl>
      </section>
    </div></template
  >
  <template v-else-if="page === 'access-keys'"
    ><div class="toolbar">
      <span>Key access, assignment, expiration, and usage</span
      ><button
        class="button primary"
        :disabled="!selectedServerId"
        @click="
          open('key');
          form.serverId = selectedServerId;
        "
      >
        <Plus :size="14" /> Create
      </button>
    </div>
    <label class="server-filter"
      >Server<select v-model="selectedServerId" required>
        <option disabled value="">Select a server</option>
        <option v-for="s in servers" :key="s.id" :value="s.id">
          {{ s.name }}
        </option>
      </select></label
    >
    <div v-if="selectedServerId && keys.length" class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Server</th>
            <th>Status</th>
            <th>User</th>
            <th>Expiration</th>
            <th>Limit / usage</th>
            <th>Remaining</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="k in keys" :key="k.id">
            <td>
              <RouterLink :to="`/access-keys/${k.id}`">{{ k.name }}</RouterLink>
            </td>
            <td>{{ servers.find((s) => s.id === k.outlineServerId)?.name }}</td>
            <td>{{ k.isActive ? "Active" : "Inactive" }}</td>
            <td>
              {{
                users.find((u) => u.id === owners[k.id])?.displayName ||
                users.find((u) => u.id === owners[k.id])?.externalId ||
                "Unassigned"
              }}
            </td>
            <td>{{ date(k.expiresAt) }}</td>
            <td>
              {{ bytes(k.dataLimitBytes) }} / {{ bytes(k.bytesTransferred) }}
            </td>
            <td>{{ bytes(k.remainingBytes) }}</td>
            <td>
              <button
                v-if="k.isActive"
                class="button small danger-outline"
                @click="
                  ask(
                    'Revoke access key',
                    `Revoke ${k.name}? Users will no longer be able to connect.`,
                    () => accessKeysApi.revoke(k.outlineServerId, k.id),
                  )
                "
              >
                Revoke
              </button>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <p v-else-if="selectedServerId">
      No access keys for this server. Create one to get started.
    </p>
    <p v-else>Select a server to view its access keys.</p></template
  >
  <template v-else-if="page === 'key-detail'"
    ><button class="back" @click="router.push('/access-keys')">
      <ArrowLeft :size="15" /> Access keys
    </button>
    <section v-if="key" class="panel">
      <div class="section-head">
        <h2>{{ key.name }}</h2>
        <button class="button" @click="copy" v-if="key.accessUrl">
          <Copy :size="14" /> Copy Access URL
        </button>
      </div>
      <p>URL remains hidden until copied.</p>
      <div class="usage-card">
        <div class="section-head">
          <h2>Usage</h2>
          <strong v-if="key.dataLimitBytes !== null"
            >{{ usagePercent(key).toFixed(0) }}% used</strong
          >
          <strong v-else>Unlimited</strong>
        </div>
        <div class="usage-bar" role="progressbar" :aria-valuenow="usagePercent(key)">
          <span :style="{ width: `${usagePercent(key)}%` }"></span>
        </div>
        <p v-if="key.dataLimitBytes !== null">
          {{ bytes(key.bytesTransferred) }} used of
          {{ bytes(key.dataLimitBytes) }}
        </p>
        <p v-else>{{ bytes(key.bytesTransferred) }} used · No data limit</p>
      </div>
      <dl>
        <dt>Status</dt>
        <dd>{{ key.isActive ? "Active" : "Inactive" }}</dd>
        <dt>Server</dt>
        <dd>{{ servers.find((s) => s.id === key?.outlineServerId)?.name }}</dd>
        <dt>Created</dt>
        <dd>{{ date(key.createdAt) }}</dd>
        <dt>Expires</dt>
        <dd>{{ date(key.expiresAt) }}</dd>
        <dt>Data limit</dt>
        <dd>{{ bytes(key.dataLimitBytes) }}</dd>
        <dt>Bytes transferred</dt>
        <dd>{{ bytes(key.bytesTransferred) }}</dd>
        <dt>Remaining</dt>
        <dd>{{ bytes(key.remainingBytes) }}</dd>
      </dl>
      <button class="button" @click="open('expiration')">Set Expiration</button>
      <button class="button" @click="open('limit')">Set Data Limit</button>
      <button
        class="button danger-outline"
        v-if="key.isActive"
        @click="
          ask(
            'Revoke access key',
            `Revoke ${key.name}? Users will lose access.`,
            () => accessKeysApi.revoke(key!.outlineServerId, key!.id),
          )
        "
      >
        Revoke
      </button>
    </section></template
  >
  <template v-else-if="page === 'users'"
    ><div class="toolbar">
      <span>Central API user records</span
      ><button class="button primary" @click="open('user')">
        <Plus :size="14" /> Create user
      </button>
    </div>
    <div v-if="users.length" class="table-wrap">
      <table>
        <thead>
          <tr>
            <th>Display name</th>
            <th>External ID</th>
            <th>Status</th>
            <th>Access keys</th>
            <th>Created</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="u in users" :key="u.id">
            <td>{{ u.displayName || "—" }}</td>
            <td>{{ u.externalId }}</td>
            <td>{{ u.isActive ? "Active" : "Inactive" }}</td>
            <td>
              {{
                Object.values(owners).filter((owner) => owner === u.id).length
              }}
            </td>
            <td>{{ date(u.createdAt) }}</td>
            <td>
              <RouterLink class="button small" :to="`/users/${u.id}`"
                >View</RouterLink
              >
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <p v-else>No users yet.</p></template
  >
  <template v-else-if="page === 'user-detail'"
    ><button class="back" @click="router.push('/users')">
      <ArrowLeft :size="15" /> Users
    </button>
    <section class="panel" v-if="user">
      <h2>{{ user.displayName || user.externalId }}</h2>
      <dl>
        <dt>External ID</dt>
        <dd>{{ user.externalId }}</dd>
        <dt>Status</dt>
        <dd>{{ user.isActive ? "Active" : "Inactive" }}</dd>
        <dt>Created</dt>
        <dd>{{ date(user.createdAt) }}</dd>
      </dl>
      <div class="section-head">
        <h2>Assigned keys</h2>
        <button class="button" :disabled="!user.isActive" @click="assign">
          Assign Key
        </button>
      </div>
      <div v-for="k in assigned" :key="k.id" class="assigned-row">
        {{ k.name }}
        <button
          class="button small"
          @click="
            ask(
              'Unassign access key',
              `Remove ${k.name} from this user? The key remains active.`,
              () => usersApi.unassign(user!.id, k.id),
            )
          "
        >
          Unassign
        </button>
      </div>
      <p v-if="!assigned.length">No keys assigned.</p>
    </section></template
  >
  <template v-else-if="page === 'operations'"
    ><div class="toolbar">
      <span>Synchronization logs and revoked-key JSON archives</span>
      <button class="button" @click="load"><RefreshCw :size="15" /> Refresh</button>
    </div>
    <section class="panel">
      <h2>Event logs</h2>
      <div v-if="logs.length" class="table-wrap"><table>
        <thead><tr><th>Time</th><th>Type</th><th>Message</th></tr></thead>
        <tbody><tr v-for="log in logs" :key="log.id">
          <td>{{ date(log.createdAt) }}</td><td>{{ log.eventType }}</td><td>{{ log.message }}</td>
        </tr></tbody>
      </table></div>
      <p v-else>No event logs.</p>
    </section>
    <section class="panel">
      <h2>Key archives</h2>
      <div v-if="archives.length" class="table-wrap"><table>
        <thead><tr><th>Key</th><th>Reason</th><th>Created</th><th></th></tr></thead>
        <tbody><tr v-for="archive in archives" :key="archive.id">
          <td>{{ archive.keyName }}</td><td>{{ archive.reason }}</td><td>{{ date(archive.createdAt) }}</td>
          <td><button class="button small" @click="viewArchive(archive.id)">View</button>
            <button class="button small" @click="downloadArchive(archive.id)">Download</button></td>
        </tr></tbody>
      </table></div>
      <p v-else>No archived keys.</p>
      <pre v-if="archiveJson" class="archive-json">{{ archiveJson }}</pre>
    </section></template
  >
  <template v-else-if="page === 'settings'"
    ><section class="panel settings">
      <h2>Central API connection</h2>
      <p>
         The API key is kept in session storage for this tab. The URL is saved
         locally.
      </p>
      <form
        @submit.prevent="
          session.configure(form.url || cfg.baseUrl, form.secret || '');
          check();
        "
      >
        <label
          >Central API base URL<input
            v-model="form.url"
            :placeholder="cfg.baseUrl || 'http://localhost:8080'"
            type="url"
            required /></label
        ><label
          >Management API Key<input
            v-model="form.secret"
            type="password"
            autocomplete="off"
            required /></label
        ><button class="button primary">
          {{ session.configured ? "Update connection" : "Connect" }}
        </button>
      </form>
      <p>Connection: {{ session.connected ? "Connected" : "Not verified" }}</p>
    </section>
    <section class="panel">
      <div class="section-head">
        <h2>API Keys</h2>
        <button class="button" @click="open('api-key')">Create API key</button>
      </div>
      <div v-for="a in apiKeys" :key="a.id" class="assigned-row">
        {{ a.name }} · {{ a.isActive ? "Active" : "Revoked" }}
        <button
          v-if="a.isActive"
          class="button small danger-outline"
          @click="
            ask(
              'Revoke API key',
              `Revoking ${a.name} immediately disables its clients.`,
              () => apiKeysApi.revoke(a.id),
            )
          "
        >
          Revoke
        </button>
      </div>
    </section></template
  >
  <template v-else
    ><section class="panel">
      <h2>Page not found</h2>
      <RouterLink to="/dashboard">Dashboard</RouterLink>
    </section></template
  >
  <ConfirmDialog
    v-if="dialog"
    :title="dialog.title"
    :message="dialog.message"
    @cancel="dialog = null"
    @confirm="confirm"
  />
  <div v-if="modal" class="overlay" @click.self="modal = ''">
    <section class="dialog form-dialog">
      <h2>
        {{
          modal === "server"
            ? "Register Outline server"
            : modal === "credential"
              ? "Update server credential"
              : modal === "key"
                ? "Create access key"
                : modal === "user"
                  ? "Create user"
                  : modal === "assign"
                    ? "Assign access key"
                    : modal === "limit"
                      ? "Set data limit"
                      : modal === "expiration"
                        ? "Set expiration"
                        : modal === "api-key"
                          ? "Create API key"
                          : "API key created"
        }}
      </h2>
      <template v-if="modal === 'once'"
        ><p class="warning">Store securely. This API key is shown once only.</p>
        <input type="password" readonly :value="once" /><button
          class="button"
          @click="copyOnce()"
        >
          Copy and close
        </button></template
      >
      <form v-else @submit.prevent="save">
        <label v-if="['server', 'key', 'api-key'].includes(modal)"
          >Name<input
            v-model.trim="form.name"
            required
            maxlength="200" /></label
        ><label v-if="modal === 'user'"
          >External ID<input
            v-model.trim="form.externalId"
            required
            maxlength="200" /></label
        ><label v-if="modal === 'user'"
          >Display name<input v-model="form.name" maxlength="200" /></label
        ><label v-if="modal === 'server'"
          >Server URL<input v-model="form.url" type="url" required /></label
        ><label v-if="['server', 'credential'].includes(modal)"
          >Management API Key<input
            v-model="form.secret"
            type="password"
            required
            autocomplete="new-password" /></label
        ><label v-if="['server', 'credential'].includes(modal)"
          >Certificate SHA-256 (optional)<input
            v-model="form.pin"
            minlength="64"
            maxlength="95"
            pattern="[A-Fa-f0-9:]+"
            placeholder="64 hexadecimal characters" /></label
        ><small v-if="modal === 'credential'"
          >Blank fingerprint preserves the stored pin.</small
        ><label v-if="modal === 'assign'"
          >Active access key<select v-model="form.keyId" required>
            <option
              v-for="k in keys.filter((x) => x.isActive && !owners[x.id])"
              :key="k.id"
              :value="k.id"
            >
              {{ k.name }}
            </option>
          </select></label
        ><label v-if="modal === 'key'"
          >Server<select v-model="form.serverId" required>
            <option v-for="s in servers" :key="s.id" :value="s.id">
              {{ s.name }}
            </option>
          </select></label
        ><label v-if="modal === 'key' || modal === 'expiration'"
          >Expires at (optional)<input
            v-model="form.expires"
            type="datetime-local" /></label
        ><label v-if="modal === 'key' || modal === 'limit'"
          >Data limit bytes (blank removes limit)<input
            v-model="form.limit"
            type="number"
            min="1"
        /></label>
        <div class="actions">
          <button type="button" class="button" @click="modal = ''">
            Cancel</button
          ><button class="button primary" :disabled="loading">
            {{ loading ? "Saving…" : "Save" }}
          </button>
        </div>
      </form>
    </section>
  </div>
  <ToastStack />
</template>
