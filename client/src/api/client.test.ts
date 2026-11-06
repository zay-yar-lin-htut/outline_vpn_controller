import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError, get, request, setApiConfig } from "./client";
import { accessKeysApi, serversApi, usersApi } from "./index";
afterEach(() => {
  vi.restoreAllMocks();
  localStorage.clear();
  sessionStorage.clear();
  setApiConfig("", "");
});
describe("Central API client", () => {
  it("uses the configured base URL and X-API-Key header without logging secrets", async () => {
    const log = vi.spyOn(console, "log");
    const fetchMock = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValue(new Response("[]", { status: 200 }));
    setApiConfig("https://central.example/api/", "private-management-secret");
    await get("/api/outline-servers");
    expect(fetchMock.mock.calls[0][0]).toBe(
      "https://central.example/api/api/outline-servers",
    );
    expect(
      new Headers(fetchMock.mock.calls[0][1]?.headers).get("X-API-Key"),
    ).toBe("private-management-secret");
    expect(log).not.toHaveBeenCalled();
  });
  it("parses successful JSON and treats 204 as empty", async () => {
    vi.spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(
        Response.json([
          {
            id: "s",
            name: "Edge",
            serverUrl: "https://edge.test",
            isActive: true,
            createdAt: "2026-01-01",
            updatedAt: "2026-01-01",
          },
        ]),
      )
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    setApiConfig("http://localhost:8080", "k");
    expect((await serversApi.list())[0].name).toBe("Edge");
    await expect(
      request("/no-content", { method: "DELETE" }),
    ).resolves.toBeUndefined();
  });
  it.each([
    [400, "The request was invalid. Check the form and try again."],
    [401, "Authentication failed. Verify the Management API Key."],
    [404, "The requested resource was not found."],
    [409, "This operation conflicts with the current resource state."],
    [500, "The Central API encountered an error."],
  ])("normalizes HTTP %i", async (status, message) => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      new Response("{}", { status }),
    );
    setApiConfig("http://central.test", "secret");
    await expect(get("/x")).rejects.toMatchObject({ status, message });
  });
  it("normalizes forbidden responses without exposing response internals", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      Response.json({ details: "private" }, { status: 403 }),
    );
    setApiConfig("http://central.test", "secret");
    await expect(get("/x")).rejects.toMatchObject({
      status: 403,
      message: "You are not allowed to perform this action.",
    });
  });
  it("does not disclose unrecognized server error bodies", async () => {
    vi.spyOn(globalThis, "fetch").mockResolvedValue(
      Response.json({ stackTrace: "private details" }, { status: 503 }),
    );
    setApiConfig("http://central.test", "secret");
    await expect(get("/x")).rejects.toThrow(
      "Central API request failed (503).",
    );
  });
  it("rejects requests before fetch when not configured", async () => {
    const fetchMock = vi.spyOn(globalThis, "fetch");
    await expect(get("/api/users")).rejects.toBeInstanceOf(ApiError);
    expect(fetchMock).not.toHaveBeenCalled();
  });
  it("maps DTO dates, optional limits and usage values without renaming", async () => {
    const payload = {
      id: "k1",
      outlineServerId: "s1",
      outlineAccessKeyId: "remote",
      name: "Key",
      accessUrl: null,
      isActive: true,
      expiresAt: "2027-01-01T00:00:00Z",
      dataLimitBytes: 1000,
      bytesTransferred: 120,
      remainingBytes: 880,
      createdAt: "2026-01-01",
      updatedAt: "2026-01-02",
    };
    const f = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValueOnce(Response.json([payload]))
      .mockResolvedValueOnce(
        Response.json([
          {
            id: "u1",
            externalId: "external",
            displayName: "User",
            isActive: true,
            createdAt: "2026-01-01",
            updatedAt: "2026-01-01",
          },
        ]),
      );
    setApiConfig("http://central.test", "x");
    expect((await accessKeysApi.list("s1"))[0]).toMatchObject({
      expiresAt: payload.expiresAt,
      dataLimitBytes: 1000,
      bytesTransferred: 120,
      remainingBytes: 880,
    });
    expect((await usersApi.list())[0]).toMatchObject({
      externalId: "external",
      displayName: "User",
    });
    expect(f).toHaveBeenCalledTimes(2);
  });
  it("keeps the key across reloads without putting it in the URL or local storage", async () => {
    const f = vi
      .spyOn(globalThis, "fetch")
      .mockResolvedValue(Response.json([]));
    setApiConfig("https://central.test", "very-secret");
    await usersApi.list();
    expect(String(f.mock.calls[0][0])).toBe("https://central.test/api/users");
    expect(String(f.mock.calls[0][0])).not.toContain("very-secret");
    expect(localStorage.getItem("central-api-url")).toBe(
      "https://central.test",
    );
    expect(localStorage.getItem("management-api-key")).toBeNull();
    expect(sessionStorage.getItem("central-management-api-key")).toBe(
      "very-secret",
    );
  });
});
