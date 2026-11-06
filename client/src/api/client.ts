export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}
const apiKeyStorageKey = "central-management-api-key";

let cfg = {
  baseUrl: localStorage.getItem("central-api-url") ?? "",
  apiKey: sessionStorage.getItem(apiKeyStorageKey) ?? "",
};
export function setApiConfig(baseUrl: string, apiKey: string) {
  cfg = { baseUrl: baseUrl.trim().replace(/\/$/, ""), apiKey };
  if (cfg.baseUrl) localStorage.setItem("central-api-url", cfg.baseUrl);
  if (cfg.apiKey) sessionStorage.setItem(apiKeyStorageKey, cfg.apiKey);
  else sessionStorage.removeItem(apiKeyStorageKey);
}
export function getApiConfig() {
  return { baseUrl: cfg.baseUrl, configured: !!cfg.baseUrl && !!cfg.apiKey };
}
export async function request<T>(
  path: string,
  init: RequestInit = {},
): Promise<T> {
  if (!cfg.baseUrl || !cfg.apiKey)
    throw new ApiError(
      401,
      "Configure the Central API URL and Management API Key in Settings.",
    );
  let r: Response;
  try {
    r = await fetch(`${cfg.baseUrl}${path}`, {
      ...init,
      headers: {
        "X-API-Key": cfg.apiKey,
        ...(init.body ? { "Content-Type": "application/json" } : {}),
        ...init.headers,
      },
    });
  } catch {
    throw new ApiError(
      0,
      "Could not reach Central API. Check the API URL and network connection.",
    );
  }
  if (r.status === 204) return undefined as T;
  if (!r.ok) {
    let b: Record<string, unknown> = {};
    try {
      b = await r.json();
    } catch {}
    const messages: Record<number, string> = {
      400: "The request was invalid. Check the form and try again.",
      401: "Authentication failed. Verify the Management API Key.",
      403: "You are not allowed to perform this action.",
      404: "The requested resource was not found.",
      409: "This operation conflicts with the current resource state.",
      500: "The Central API encountered an error.",
    };
    throw new ApiError(
      r.status,
      typeof b.error === "string"
        ? b.error
        : (messages[r.status] ?? `Central API request failed (${r.status}).`),
    );
  }
  return r.json() as Promise<T>;
}
export const get = <T>(p: string) => request<T>(p);
export const post = <T>(p: string, b?: unknown) =>
  request<T>(p, {
    method: "POST",
    ...(b === undefined ? {} : { body: JSON.stringify(b) }),
  });
export const put = <T>(p: string, b: unknown) =>
  request<T>(p, { method: "PUT", body: JSON.stringify(b) });
export const del = <T = void>(p: string) => request<T>(p, { method: "DELETE" });
