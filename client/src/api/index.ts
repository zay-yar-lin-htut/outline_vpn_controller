import { del, get, post, put } from "./client";
import type {
  AccessKey,
  ApiKeyMetadata,
  Server,
  ServerInfo,
  Usage,
  User,
  EventLog,
  KeyArchive,
} from "../types/api";
import { getApiConfig } from "./client";
export const healthApi = {
  async api() {
    return health("/health");
  },
  async database() {
    return health("/health/database");
  },
};
async function health(p: string) {
  const { baseUrl } = getApiConfig();
  if (!baseUrl) throw Error("Set the Central API URL in Settings.");
  const r = await fetch(baseUrl + p);
  if (!r.ok) throw Error("Health check failed.");
  return r.json() as Promise<{ status: string }>;
}
export const serversApi = {
  list: () => get<Server[]>("/api/outline-servers"),
  get: (id: string) => get<Server>(`/api/outline-servers/${id}`),
  info: (id: string) => get<ServerInfo>(`/api/outline-servers/${id}/info`),
  create: (v: unknown) => post<Server>("/api/outline-servers", v),
  activate: (id: string) => post<Server>(`/api/outline-servers/${id}/activate`),
  deactivate: (id: string) =>
    post<Server>(`/api/outline-servers/${id}/deactivate`),
  credential: (id: string, v: unknown) =>
    put<Server>(`/api/outline-servers/${id}/credential`, v),
  sync: (id: string) =>
    post<{ serverId: string; changed: number; synchronizedAt: string }>(
      `/api/outline-servers/${id}/sync`,
      {},
    ),
};
export const accessKeysApi = {
  list: (s: string) =>
    get<AccessKey[]>(`/api/outline-servers/${s}/access-keys`),
  get: (s: string, id: string) =>
    get<AccessKey>(`/api/outline-servers/${s}/access-keys/${id}`),
  create: (s: string, v: unknown) =>
    post<AccessKey>(`/api/outline-servers/${s}/access-keys`, v),
  usage: (s: string, id: string) =>
    get<Usage>(`/api/outline-servers/${s}/access-keys/${id}/usage`),
  expiration: (s: string, id: string, expiresAt: string | null) =>
    put<AccessKey>(`/api/outline-servers/${s}/access-keys/${id}/expiration`, {
      expiresAt,
    }),
  limit: (s: string, id: string, dataLimitBytes: number | null) =>
    put<AccessKey>(`/api/outline-servers/${s}/access-keys/${id}/data-limit`, {
      dataLimitBytes,
    }),
  revoke: (s: string, id: string) =>
    del(`/api/outline-servers/${s}/access-keys/${id}`),
};
export const usersApi = {
  list: () => get<User[]>("/api/users"),
  get: (id: string) => get<User>(`/api/users/${id}`),
  create: (v: unknown) => post<User>("/api/users", v),
  keys: (id: string) => get<AccessKey[]>(`/api/users/${id}/access-keys`),
  assign: (u: string, k: string) =>
    post<AccessKey>(`/api/users/${u}/access-keys/${k}`),
  unassign: (u: string, k: string) => del(`/api/users/${u}/access-keys/${k}`),
};
export const apiKeysApi = {
  list: () => get<ApiKeyMetadata[]>("/api/api-keys"),
  create: (name: string) =>
    post<{ id: string; name: string; apiKey: string; warning: string }>(
      "/api/api-keys",
      { name },
    ),
  revoke: (id: string) => del(`/api/api-keys/${id}`),
};
export const operationsApi = {
  logs: () => get<EventLog[]>("/api/operations/logs"),
  archives: () => get<KeyArchive[]>("/api/operations/archives"),
  archiveView: (id: string) => get<string>(`/api/operations/archives/${id}/view`),
  archiveDownloadUrl: (id: string) =>
    `${getApiConfig().baseUrl}/api/operations/archives/${id}/download`,
};
