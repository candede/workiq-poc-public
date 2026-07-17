export type AuthStartResponse = {
  sessionId: string;
  email: string;
  tenantDomain: string;
  tenantDisplayName: string;
  expiresAt: string;
};

export type AccessTokenDebugItem = {
  name: string;
  resource: string;
  scope: string;
  tokenType: string;
  expiresAt: string;
  accessToken: string;
};

export type AccessTokenDebugResponse = {
  tokens: AccessTokenDebugItem[];
};

export type AgentInstructionsResponse = {
  versionId: string;
  template: string;
  instructions: string;
  createdAt: string;
  historyCount: number;
  historyLimit: number;
};

export type AgentInstructionHistoryItem = {
  versionId: string;
  createdAt: string;
  isActive: boolean;
  preview: string;
};

export type AgentInstructionHistoryResponse = {
  items: AgentInstructionHistoryItem[];
  historyLimit: number;
};

export type AgentInstructionVersionResponse = {
  versionId: string;
  template: string;
  instructions: string;
  createdAt: string;
  isActive: boolean;
};

export type AgentRuntimeSettingsValues = {
  maxModelSchemaPayloadBytes: number;
  maxStreamToolPayloadBytes: number;
  streamBufferCapacity: number;
};

export type AgentRuntimeSettingRange = {
  minimum: number;
  maximum: number;
};

export type AgentRuntimeSettingsResponse = {
  current: AgentRuntimeSettingsValues;
  configuredDefaults: AgentRuntimeSettingsValues;
  limits: {
    maxModelSchemaPayloadBytes: AgentRuntimeSettingRange;
    maxStreamToolPayloadBytes: AgentRuntimeSettingRange;
    streamBufferCapacity: AgentRuntimeSettingRange;
  };
  scope: string;
};

function isAgentRuntimeSettingRange(
  value: unknown,
): value is AgentRuntimeSettingRange {
  if (!value || typeof value !== "object") return false;

  const range = value as Record<string, unknown>;
  return (
    Number.isInteger(range.minimum) &&
    Number.isInteger(range.maximum) &&
    (range.minimum as number) <= (range.maximum as number)
  );
}

function isAgentRuntimeSettingsValues(
  value: unknown,
): value is AgentRuntimeSettingsValues {
  if (!value || typeof value !== "object") return false;

  const settings = value as Record<string, unknown>;
  return (
    Number.isInteger(settings.maxModelSchemaPayloadBytes) &&
    Number.isInteger(settings.maxStreamToolPayloadBytes) &&
    Number.isInteger(settings.streamBufferCapacity)
  );
}

function isAgentRuntimeSettingsResponse(
  value: unknown,
): value is AgentRuntimeSettingsResponse {
  if (!value || typeof value !== "object") return false;

  const response = value as Record<string, unknown>;
  if (
    !isAgentRuntimeSettingsValues(response.current) ||
    !isAgentRuntimeSettingsValues(response.configuredDefaults) ||
    !response.limits ||
    typeof response.limits !== "object" ||
    typeof response.scope !== "string"
  ) {
    return false;
  }

  const limits = response.limits as Record<string, unknown>;
  if (
    !isAgentRuntimeSettingRange(limits.maxModelSchemaPayloadBytes) ||
    !isAgentRuntimeSettingRange(limits.maxStreamToolPayloadBytes) ||
    !isAgentRuntimeSettingRange(limits.streamBufferCapacity)
  ) {
    return false;
  }

  const current = response.current;
  const defaults = response.configuredDefaults;
  return (
    current.maxModelSchemaPayloadBytes >=
      limits.maxModelSchemaPayloadBytes.minimum &&
    current.maxModelSchemaPayloadBytes <=
      limits.maxModelSchemaPayloadBytes.maximum &&
    current.maxStreamToolPayloadBytes >=
      limits.maxStreamToolPayloadBytes.minimum &&
    current.maxStreamToolPayloadBytes <=
      limits.maxStreamToolPayloadBytes.maximum &&
    current.streamBufferCapacity >= limits.streamBufferCapacity.minimum &&
    current.streamBufferCapacity <= limits.streamBufferCapacity.maximum &&
    defaults.maxModelSchemaPayloadBytes >=
      limits.maxModelSchemaPayloadBytes.minimum &&
    defaults.maxModelSchemaPayloadBytes <=
      limits.maxModelSchemaPayloadBytes.maximum &&
    defaults.maxStreamToolPayloadBytes >=
      limits.maxStreamToolPayloadBytes.minimum &&
    defaults.maxStreamToolPayloadBytes <=
      limits.maxStreamToolPayloadBytes.maximum &&
    defaults.streamBufferCapacity >= limits.streamBufferCapacity.minimum &&
    defaults.streamBufferCapacity <= limits.streamBufferCapacity.maximum
  );
}

function isAgentInstructionsResponse(
  value: unknown,
): value is AgentInstructionsResponse {
  if (!value || typeof value !== "object") {
    return false;
  }

  const response = value as Record<string, unknown>;
  return (
    typeof response.versionId === "string" &&
    response.versionId.length > 0 &&
    typeof response.template === "string" &&
    response.template.trim().length > 0 &&
    typeof response.instructions === "string" &&
    response.instructions.trim().length > 0 &&
    isTimestamp(response.createdAt) &&
    Number.isInteger(response.historyCount) &&
    Number(response.historyCount) >= 1 &&
    Number.isInteger(response.historyLimit) &&
    Number(response.historyLimit) >= Number(response.historyCount)
  );
}

function isAgentInstructionHistoryItem(
  value: unknown,
): value is AgentInstructionHistoryItem {
  if (!value || typeof value !== "object") return false;

  const item = value as Record<string, unknown>;
  return (
    typeof item.versionId === "string" &&
    item.versionId.length > 0 &&
    isTimestamp(item.createdAt) &&
    typeof item.isActive === "boolean" &&
    typeof item.preview === "string" &&
    item.preview.length > 0
  );
}

function isAgentInstructionHistoryResponse(
  value: unknown,
): value is AgentInstructionHistoryResponse {
  if (!value || typeof value !== "object") return false;

  const response = value as Record<string, unknown>;
  if (
    !Array.isArray(response.items) ||
    !response.items.every(isAgentInstructionHistoryItem) ||
    !Number.isInteger(response.historyLimit) ||
    Number(response.historyLimit) < response.items.length ||
    response.items.length === 0
  ) {
    return false;
  }

  return response.items.filter((item) => item.isActive).length === 1;
}

function isAgentInstructionVersionResponse(
  value: unknown,
): value is AgentInstructionVersionResponse {
  if (!value || typeof value !== "object") return false;

  const response = value as Record<string, unknown>;
  return (
    typeof response.versionId === "string" &&
    response.versionId.length > 0 &&
    typeof response.template === "string" &&
    response.template.trim().length > 0 &&
    typeof response.instructions === "string" &&
    response.instructions.trim().length > 0 &&
    isTimestamp(response.createdAt) &&
    typeof response.isActive === "boolean"
  );
}

function isTimestamp(value: unknown): value is string {
  return typeof value === "string" && !Number.isNaN(Date.parse(value));
}

export type ConversationSummary = {
  conversationId: string;
  title: string;
  createdAt: string;
  updatedAt: string;
};

export type StreamToolEventData = {
  toolName: string;
  summary?: string;
  argumentsJson?: string;
  resultJson?: string;
  callId?: string;
};

export type ChatStreamEvent =
  | { eventType: "text_chunk"; text: string; tool?: undefined }
  | { eventType: "tool_call"; tool: StreamToolEventData; text?: undefined }
  | { eventType: "tool_result"; tool: StreamToolEventData; text?: undefined }
  | { eventType: "done"; text?: undefined; tool?: undefined }
  | { eventType: "error"; text: string; tool?: undefined };

type ApiError = {
  code: string;
  message: string;
};

export class ApiRequestError extends Error {
  readonly status: number;
  readonly code?: string;

  constructor(message: string, status: number, code?: string) {
    super(message);
    this.name = "ApiRequestError";
    this.status = status;
    this.code = code;
  }
}

export function isSessionExpiredError(error: unknown): boolean {
  return error instanceof ApiRequestError && error.status === 401;
}

const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? "http://localhost:5027";

export async function startSession(email: string): Promise<AuthStartResponse> {
  window.location.assign(
    `${apiBaseUrl}/api/auth/login?email=${encodeURIComponent(email)}`,
  );

  return new Promise<AuthStartResponse>(() => {});
}

export async function listConversations(
  sessionId: string,
): Promise<ConversationSummary[]> {
  const response = await fetch(
    `${apiBaseUrl}/api/conversations?sessionId=${encodeURIComponent(sessionId)}`,
  );

  if (!response.ok) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }

    throw new ApiRequestError(
      error?.message ?? `Request failed with status ${response.status}`,
      response.status,
      error?.code,
    );
  }

  return (await response.json()) as ConversationSummary[];
}

export async function createConversation(
  sessionId: string,
): Promise<ConversationSummary> {
  return postJson<ConversationSummary>("/api/conversations", { sessionId });
}

export async function deleteConversation(
  sessionId: string,
  conversationId: string,
): Promise<void> {
  const response = await fetch(
    `${apiBaseUrl}/api/conversations/${encodeURIComponent(conversationId)}?sessionId=${encodeURIComponent(sessionId)}`,
    { method: "DELETE" },
  );

  if (!response.ok) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }

    throw new ApiRequestError(
      error?.message ?? `Request failed with status ${response.status}`,
      response.status,
      error?.code,
    );
  }
}

export async function getAccessTokens(
  sessionId: string,
): Promise<AccessTokenDebugResponse> {
  const response = await fetch(`${apiBaseUrl}/api/debug/access-tokens`, {
    headers: { "X-Session-Id": sessionId },
    cache: "no-store",
  });

  if (!response.ok) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }

    throw new ApiRequestError(
      error?.message ??
        (response.status === 404
          ? "Access token debugging is only available when the backend is running in Development."
          : `Request failed with status ${response.status}`),
      response.status,
      error?.code,
    );
  }

  return (await response.json()) as AccessTokenDebugResponse;
}

export async function getAgentInstructions(
  sessionId: string,
  signal: AbortSignal,
): Promise<AgentInstructionsResponse> {
  return requestAgentInstructionApi(
    sessionId,
    "/api/agent/instructions",
    "GET",
    undefined,
    signal,
    isAgentInstructionsResponse,
    "agent instructions",
  );
}

export async function getAgentInstructionHistory(
  sessionId: string,
  signal: AbortSignal,
): Promise<AgentInstructionHistoryResponse> {
  return requestAgentInstructionApi(
    sessionId,
    "/api/agent/instructions/history",
    "GET",
    undefined,
    signal,
    isAgentInstructionHistoryResponse,
    "instruction history",
  );
}

export async function getAgentInstructionVersion(
  sessionId: string,
  versionId: string,
  signal: AbortSignal,
): Promise<AgentInstructionVersionResponse> {
  return requestAgentInstructionApi(
    sessionId,
    `/api/agent/instructions/history/${encodeURIComponent(versionId)}`,
    "GET",
    undefined,
    signal,
    isAgentInstructionVersionResponse,
    "instruction version",
  );
}

export async function saveAgentInstructions(
  sessionId: string,
  template: string,
  signal: AbortSignal,
): Promise<AgentInstructionsResponse> {
  return requestAgentInstructionApi(
    sessionId,
    "/api/agent/instructions/versions",
    "POST",
    { template },
    signal,
    isAgentInstructionsResponse,
    "saved instructions",
  );
}

export async function activateAgentInstructionVersion(
  sessionId: string,
  versionId: string,
  signal: AbortSignal,
): Promise<AgentInstructionsResponse> {
  return requestAgentInstructionApi(
    sessionId,
    "/api/agent/instructions/active",
    "PUT",
    { versionId },
    signal,
    isAgentInstructionsResponse,
    "activated instructions",
  );
}

async function requestAgentInstructionApi<T>(
  sessionId: string,
  route: string,
  method: "GET" | "POST" | "PUT",
  body: Record<string, string> | undefined,
  signal: AbortSignal,
  isResponse: (value: unknown) => value is T,
  responseName: string,
): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${route}`, {
    method,
    headers: {
      ...(body ? { "Content-Type": "application/json" } : {}),
      "X-Session-Id": sessionId,
    },
    body: body ? JSON.stringify(body) : undefined,
    cache: "no-store",
    signal,
  });

  if (!response.ok) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }

    throw new ApiRequestError(
      error?.message ?? `Request failed with status ${response.status}`,
      response.status,
      error?.code,
    );
  }

  const responseBody: unknown = await response.json();
  if (!isResponse(responseBody)) {
    throw new Error(`The server returned invalid ${responseName}.`);
  }

  return responseBody;
}

export async function getAgentRuntimeSettings(
  sessionId: string,
  signal: AbortSignal,
): Promise<AgentRuntimeSettingsResponse> {
  return requestAgentRuntimeSettings(sessionId, "GET", undefined, signal);
}

export async function updateAgentRuntimeSettings(
  sessionId: string,
  settings: AgentRuntimeSettingsValues,
  signal: AbortSignal,
): Promise<AgentRuntimeSettingsResponse> {
  return requestAgentRuntimeSettings(sessionId, "PUT", settings, signal);
}

async function requestAgentRuntimeSettings(
  sessionId: string,
  method: "GET" | "PUT",
  settings: AgentRuntimeSettingsValues | undefined,
  signal: AbortSignal,
): Promise<AgentRuntimeSettingsResponse> {
  const response = await fetch(`${apiBaseUrl}/api/agent/settings`, {
    method,
    headers: {
      ...(settings ? { "Content-Type": "application/json" } : {}),
      "X-Session-Id": sessionId,
    },
    body: settings ? JSON.stringify(settings) : undefined,
    cache: "no-store",
    signal,
  });

  if (!response.ok) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }

    throw new ApiRequestError(
      error?.message ?? `Request failed with status ${response.status}`,
      response.status,
      error?.code,
    );
  }

  const body: unknown = await response.json();
  if (!isAgentRuntimeSettingsResponse(body)) {
    throw new Error("The server returned invalid agent runtime settings.");
  }

  return body;
}

export async function* streamPrompt(
  sessionId: string,
  conversationId: string,
  prompt: string,
  skillsEnabled: boolean,
  signal?: AbortSignal,
): AsyncGenerator<ChatStreamEvent> {
  const response = await fetch(`${apiBaseUrl}/api/chat/stream`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ sessionId, conversationId, prompt, skillsEnabled }),
    signal,
  });

  if (!response.ok || !response.body) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }
    throw new ApiRequestError(
      error?.message ?? `Request failed with status ${response.status}`,
      response.status,
      error?.code,
    );
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = "";

  try {
    while (true) {
      const { done, value } = await reader.read();
      buffer += done
        ? decoder.decode()
        : decoder.decode(value, { stream: true });
      const parts = buffer.split(/\r?\n\r?\n/);
      buffer = done ? "" : (parts.pop() ?? "");

      for (const part of parts) {
        const event = parseServerSentEvent(part);
        if (event) {
          yield event;
        }
      }

      if (done) break;
    }
  } finally {
    reader.releaseLock();
  }
}

function parseServerSentEvent(block: string): ChatStreamEvent | undefined {
  const data = block
    .split(/\r?\n/)
    .filter((line) => line.startsWith("data:"))
    .map((line) => line.slice(5).trimStart())
    .join("\n");

  if (!data) return undefined;

  try {
    return JSON.parse(data) as ChatStreamEvent;
  } catch {
    throw new Error("The chat stream returned a malformed event.");
  }
}

export async function logout(sessionId: string): Promise<void> {
  await fetch(`${apiBaseUrl}/api/auth/logout`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ sessionId }),
  });
}

async function postJson<T>(path: string, body: unknown): Promise<T> {
  const response = await fetch(`${apiBaseUrl}${path}`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });

  if (!response.ok) {
    let error: ApiError | undefined;
    try {
      error = (await response.json()) as ApiError;
    } catch {
      error = undefined;
    }

    throw new ApiRequestError(
      error?.message ?? `Request failed with status ${response.status}`,
      response.status,
      error?.code,
    );
  }

  return (await response.json()) as T;
}
