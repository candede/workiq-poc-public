import { useCallback, useEffect, useState } from "react";
import "./AppDesign.css";
import type {
  AccessTokenDebugResponse,
  AgentInstructionHistoryResponse,
  AgentInstructionVersionResponse,
  AgentInstructionsResponse,
  AgentRuntimeSettingsResponse,
  AgentRuntimeSettingsValues,
  AuthStartResponse,
  ChatStreamEvent,
} from "./api/client";
import {
  activateAgentInstructionVersion,
  getAccessTokens,
  getAgentInstructionHistory,
  getAgentInstructionVersion,
  getAgentInstructions,
  getAgentRuntimeSettings,
  logout,
  saveAgentInstructions,
  startSession,
  streamPrompt,
  updateAgentRuntimeSettings,
} from "./api/client";
import { ChatView } from "./components/ChatView";
import { LoginView } from "./components/LoginView";

const sessionStorageKey = "workiq-session";
const lastEmailStorageKey = "workiq-last-email";

function isUsableSession(value: unknown): value is AuthStartResponse {
  if (!value || typeof value !== "object") {
    return false;
  }

  const session = value as Record<string, unknown>;
  const requiredValues = [
    session.sessionId,
    session.email,
    session.tenantDomain,
    session.tenantDisplayName,
    session.expiresAt,
  ];
  const expiresAt =
    typeof session.expiresAt === "string"
      ? Date.parse(session.expiresAt)
      : Number.NaN;

  return (
    requiredValues.every(
      (item) => typeof item === "string" && item.trim().length > 0,
    ) &&
    Number.isFinite(expiresAt) &&
    expiresAt > Date.now()
  );
}

function readStoredSession(): AuthStartResponse | null {
  const stored = sessionStorage.getItem(sessionStorageKey);

  if (!stored) {
    return null;
  }

  try {
    const session: unknown = JSON.parse(stored);
    if (!isUsableSession(session)) {
      sessionStorage.removeItem(sessionStorageKey);
      return null;
    }

    return session;
  } catch {
    sessionStorage.removeItem(sessionStorageKey);
    return null;
  }
}

function readLastEmail(): string {
  return localStorage.getItem(lastEmailStorageKey) ?? "";
}

function readRedirectParameters(): URLSearchParams {
  const fragment = new URLSearchParams(window.location.hash.replace(/^#/, ""));
  return fragment.has("sessionId") || fragment.has("authError")
    ? fragment
    : new URLSearchParams(window.location.search);
}

function readRedirectSession(): AuthStartResponse | null {
  const params = readRedirectParameters();
  const sessionId = params.get("sessionId");
  const email = params.get("email");
  const tenantDomain = params.get("tenantDomain");
  const tenantDisplayName = params.get("tenantDisplayName");
  const expiresAt = params.get("expiresAt");
  if (
    !sessionId ||
    !email ||
    !tenantDomain ||
    !tenantDisplayName ||
    !expiresAt
  ) {
    return null;
  }

  const session = {
    sessionId,
    email,
    tenantDomain,
    tenantDisplayName,
    expiresAt,
  };

  return isUsableSession(session) ? session : null;
}

function readRedirectError(): string | null {
  return readRedirectParameters().get("authError");
}

function clearRedirectParameters() {
  if (!window.location.search && !window.location.hash) {
    return;
  }

  window.history.replaceState(null, document.title, window.location.pathname);
}

function App() {
  const [session, setSession] = useState<AuthStartResponse | null>(() => {
    const redirectSession = readRedirectSession();
    if (redirectSession) {
      sessionStorage.setItem(
        sessionStorageKey,
        JSON.stringify(redirectSession),
      );
      localStorage.setItem(lastEmailStorageKey, redirectSession.email);
      return redirectSession;
    }

    return readStoredSession();
  });
  const [lastEmail, setLastEmail] = useState(readLastEmail);
  const [loginError, setLoginError] = useState<string | null>(
    readRedirectError,
  );
  useEffect(clearRedirectParameters, []);

  async function handleLogin(email: string) {
    const trimmedEmail = email.trim();
    setLoginError(null);
    localStorage.setItem(lastEmailStorageKey, trimmedEmail);
    setLastEmail(trimmedEmail);

    try {
      const nextSession = await startSession(trimmedEmail);
      const rememberedEmail = nextSession.email || trimmedEmail;

      sessionStorage.setItem(sessionStorageKey, JSON.stringify(nextSession));
      localStorage.setItem(lastEmailStorageKey, rememberedEmail);
      setLastEmail(rememberedEmail);
      setSession(nextSession);
    } catch (caught) {
      setLoginError(caught instanceof Error ? caught.message : "Login failed");
    }
  }

  function handleStreamPrompt(
    conversationId: string,
    prompt: string,
    skillsEnabled: boolean,
    signal: AbortSignal,
  ): AsyncGenerator<ChatStreamEvent> {
    if (!session) {
      throw new Error("Session is missing");
    }
    return streamPrompt(
      session.sessionId,
      conversationId,
      prompt,
      skillsEnabled,
      signal,
    );
  }

  function handleGetAccessTokens(): Promise<AccessTokenDebugResponse> {
    if (!session) {
      throw new Error("Session is missing");
    }

    return getAccessTokens(session.sessionId);
  }

  const handleGetSystemInstructions = useCallback(
    (signal: AbortSignal): Promise<AgentInstructionsResponse> => {
      if (!session) throw new Error("Session is missing");
      return getAgentInstructions(session.sessionId, signal);
    },
    [session],
  );

  const handleGetInstructionHistory = useCallback(
    (signal: AbortSignal): Promise<AgentInstructionHistoryResponse> => {
      if (!session) throw new Error("Session is missing");
      return getAgentInstructionHistory(session.sessionId, signal);
    },
    [session],
  );

  const handleGetInstructionVersion = useCallback(
    (
      versionId: string,
      signal: AbortSignal,
    ): Promise<AgentInstructionVersionResponse> => {
      if (!session) throw new Error("Session is missing");
      return getAgentInstructionVersion(session.sessionId, versionId, signal);
    },
    [session],
  );

  const handleSaveInstructions = useCallback(
    (
      template: string,
      signal: AbortSignal,
    ): Promise<AgentInstructionsResponse> => {
      if (!session) throw new Error("Session is missing");
      return saveAgentInstructions(session.sessionId, template, signal);
    },
    [session],
  );

  const handleActivateInstructionVersion = useCallback(
    (
      versionId: string,
      signal: AbortSignal,
    ): Promise<AgentInstructionsResponse> => {
      if (!session) throw new Error("Session is missing");
      return activateAgentInstructionVersion(
        session.sessionId,
        versionId,
        signal,
      );
    },
    [session],
  );

  const handleGetAgentSettings = useCallback(
    (signal: AbortSignal): Promise<AgentRuntimeSettingsResponse> => {
      if (!session) {
        throw new Error("Session is missing");
      }

      return getAgentRuntimeSettings(session.sessionId, signal);
    },
    [session],
  );

  const handleUpdateAgentSettings = useCallback(
    (
      settings: AgentRuntimeSettingsValues,
      signal: AbortSignal,
    ): Promise<AgentRuntimeSettingsResponse> => {
      if (!session) {
        throw new Error("Session is missing");
      }

      return updateAgentRuntimeSettings(session.sessionId, settings, signal);
    },
    [session],
  );

  async function handleLogout() {
    try {
      if (session) {
        await logout(session.sessionId);
      }
    } finally {
      sessionStorage.removeItem(sessionStorageKey);
      setSession(null);
    }
  }

  const handleSessionExpired = useCallback(() => {
    sessionStorage.removeItem(sessionStorageKey);
    setSession(null);
  }, []);

  return (
    <div className="app-frame">
      <div className="app-content">
        {!session ? (
          <LoginView
            onLogin={handleLogin}
            error={loginError}
            lastEmail={lastEmail}
          />
        ) : (
          <ChatView
            session={session}
            onGetAccessTokens={handleGetAccessTokens}
            onGetAgentSettings={handleGetAgentSettings}
            onGetInstructionHistory={handleGetInstructionHistory}
            onGetInstructionVersion={handleGetInstructionVersion}
            onGetSystemInstructions={handleGetSystemInstructions}
            onActivateInstructionVersion={handleActivateInstructionVersion}
            onSaveInstructions={handleSaveInstructions}
            onStreamPrompt={handleStreamPrompt}
            onUpdateAgentSettings={handleUpdateAgentSettings}
            onLogout={handleLogout}
            onSessionExpired={handleSessionExpired}
          />
        )}
      </div>
    </div>
  );
}

export default App;
