export interface Server {
  id: string;
  name: string;
  serverUrl: string;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}
export interface ServerInfo {
  name: string | null;
  serverId: string | null;
  metricsEnabled: boolean;
  createdTimestampMs: number;
  version: string | null;
  portForNewAccessKeys: number | null;
  hostnameForAccessKeys: string | null;
  accessKeyDataLimit: { bytes: number } | null;
}
export interface AccessKey {
  id: string;
  outlineServerId: string;
  outlineAccessKeyId: string;
  name: string;
  accessUrl: string | null;
  isActive: boolean;
  expiresAt: string | null;
  dataLimitBytes: number | null;
  bytesTransferred: number;
  remainingBytes: number | null;
  createdAt: string;
  updatedAt: string;
}
export interface Usage {
  accessKeyId: string;
  bytesTransferred: number;
  dataLimitBytes: number | null;
  remainingBytes: number | null;
}
export interface EventLog {
  id: string;
  level: string;
  eventType: string;
  message: string;
  outlineServerId: string | null;
  outlineAccessKeyId: string | null;
  createdAt: string;
}
export interface KeyArchive {
  id: string;
  outlineServerId: string;
  outlineAccessKeyId: string;
  keyName: string;
  reason: string;
  createdAt: string;
}
export interface User {
  id: string;
  externalId: string;
  displayName: string | null;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}
export interface ApiKeyMetadata {
  id: string;
  name: string;
  isActive: boolean;
  lastUsedAt: string | null;
  createdAt: string;
  updatedAt: string;
}
