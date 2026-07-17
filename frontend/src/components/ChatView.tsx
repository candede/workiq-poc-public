import { useEffect, useLayoutEffect, useRef, useState } from "react";
import ReactMarkdown, { type Components } from "react-markdown";
import remarkGfm from "remark-gfm";
import {
  Bot,
  Building2,
  Check,
  ChevronRight,
  Copy,
  KeyRound,
  Layers3,
  LogOut,
  Plus,
  ScrollText,
  Send,
  Settings2,
  SlidersHorizontal,
  Sparkles,
  Trash2,
  UserRound,
  X,
} from "lucide-react";
import {
  createConversation,
  deleteConversation,
  isSessionExpiredError,
  listConversations,
  type AccessTokenDebugItem,
  type AccessTokenDebugResponse,
  type AgentInstructionHistoryResponse,
  type AgentInstructionVersionResponse,
  type AgentInstructionsResponse,
  type AgentRuntimeSettingsResponse,
  type AgentRuntimeSettingsValues,
  type AuthStartResponse,
  type ChatStreamEvent,
  type ConversationSummary,
} from "../api/client";
import { AppFooter } from "./AppFooter";
import { AgentInstructionsModal } from "./AgentInstructionsModal";
import { AgentSettingsModal } from "./AgentSettingsModal";

type ToolActivity = {
  id: string;
  callId?: string;
  toolName: string;
  phase: "calling" | "done";
  summary: string;
  argumentsJson?: string;
  resultJson?: string;
};

type ChatMessage = {
  id: string;
  role: "user" | "assistant";
  content: string;
  toolActivities: ToolActivity[];
  isStreaming: boolean;
  skillsEnabled?: boolean;
};

type ConversationState = ConversationSummary & {
  messages: ChatMessage[];
};

const emptyMessages: ChatMessage[] = [];
const skillsEnabledStorageKey = "workiq-skills-enabled";

const markdownComponents: Components = {
  a: ({ href, children }) => (
    <a href={href} target="_blank" rel="noreferrer">
      {children}
    </a>
  ),
};

type StoredChatState = {
  activeConversationId: string | null;
  conversations: ConversationState[];
};

function readSkillsEnabled(): boolean {
  return localStorage.getItem(skillsEnabledStorageKey) !== "false";
}

type ChatViewProps = {
  session: AuthStartResponse;
  onGetAccessTokens: () => Promise<AccessTokenDebugResponse>;
  onGetAgentSettings: (
    signal: AbortSignal,
  ) => Promise<AgentRuntimeSettingsResponse>;
  onGetInstructionHistory: (
    signal: AbortSignal,
  ) => Promise<AgentInstructionHistoryResponse>;
  onGetInstructionVersion: (
    versionId: string,
    signal: AbortSignal,
  ) => Promise<AgentInstructionVersionResponse>;
  onGetSystemInstructions: (
    signal: AbortSignal,
  ) => Promise<AgentInstructionsResponse>;
  onActivateInstructionVersion: (
    versionId: string,
    signal: AbortSignal,
  ) => Promise<AgentInstructionsResponse>;
  onSaveInstructions: (
    template: string,
    signal: AbortSignal,
  ) => Promise<AgentInstructionsResponse>;
  onStreamPrompt: (
    conversationId: string,
    prompt: string,
    skillsEnabled: boolean,
    signal: AbortSignal,
  ) => AsyncGenerator<ChatStreamEvent>;
  onUpdateAgentSettings: (
    settings: AgentRuntimeSettingsValues,
    signal: AbortSignal,
  ) => Promise<AgentRuntimeSettingsResponse>;
  onLogout: () => Promise<void>;
  onSessionExpired: () => void;
};

function buildChatStateStorageKey(sessionId: string): string {
  return `workiq-chat-state:${sessionId}`;
}

function isToolActivity(value: unknown): value is ToolActivity {
  if (!value || typeof value !== "object") return false;

  const activity = value as Record<string, unknown>;
  return (
    typeof activity.id === "string" &&
    (activity.callId === undefined || typeof activity.callId === "string") &&
    typeof activity.toolName === "string" &&
    (activity.phase === "calling" || activity.phase === "done") &&
    typeof activity.summary === "string" &&
    (activity.argumentsJson === undefined ||
      typeof activity.argumentsJson === "string") &&
    (activity.resultJson === undefined ||
      typeof activity.resultJson === "string")
  );
}

function isChatMessage(value: unknown): value is ChatMessage {
  if (!value || typeof value !== "object") return false;

  const message = value as Record<string, unknown>;
  return (
    typeof message.id === "string" &&
    (message.role === "user" || message.role === "assistant") &&
    typeof message.content === "string" &&
    Array.isArray(message.toolActivities) &&
    message.toolActivities.every(isToolActivity) &&
    typeof message.isStreaming === "boolean" &&
    (message.skillsEnabled === undefined ||
      typeof message.skillsEnabled === "boolean")
  );
}

function isConversationState(value: unknown): value is ConversationState {
  if (!value || typeof value !== "object") return false;

  const conversation = value as Record<string, unknown>;
  return (
    typeof conversation.conversationId === "string" &&
    typeof conversation.title === "string" &&
    typeof conversation.createdAt === "string" &&
    Number.isFinite(Date.parse(conversation.createdAt)) &&
    typeof conversation.updatedAt === "string" &&
    Number.isFinite(Date.parse(conversation.updatedAt)) &&
    Array.isArray(conversation.messages) &&
    conversation.messages.every(isChatMessage)
  );
}

function buildPersistedChatState(state: StoredChatState): StoredChatState {
  return {
    ...state,
    conversations: state.conversations.map((conversation) => ({
      ...conversation,
      messages: conversation.messages.map((message) => ({
        ...message,
        toolActivities: message.toolActivities.map((activity) => ({
          id: activity.id,
          callId: activity.callId,
          toolName: activity.toolName,
          phase: activity.phase,
          summary: activity.summary,
        })),
      })),
    })),
  };
}

function readStoredChatState(sessionId: string): StoredChatState | null {
  const raw = sessionStorage.getItem(buildChatStateStorageKey(sessionId));
  if (!raw) {
    return null;
  }

  try {
    const state: unknown = JSON.parse(raw);
    if (!state || typeof state !== "object") {
      throw new Error("Invalid stored chat state");
    }

    const candidate = state as Record<string, unknown>;
    if (
      (candidate.activeConversationId !== null &&
        typeof candidate.activeConversationId !== "string") ||
      !Array.isArray(candidate.conversations) ||
      !candidate.conversations.every(isConversationState)
    ) {
      throw new Error("Invalid stored chat state");
    }

    return buildPersistedChatState(state as StoredChatState);
  } catch {
    sessionStorage.removeItem(buildChatStateStorageKey(sessionId));
    return null;
  }
}

function normalizeConversationTitle(prompt: string): string {
  const collapsed = prompt.trim().split(/\s+/).filter(Boolean).join(" ");

  if (!collapsed) {
    return "New conversation";
  }

  return collapsed.length <= 48
    ? collapsed
    : `${collapsed.slice(0, 45).trimEnd()}...`;
}

function sortConversations(
  conversations: ConversationState[],
): ConversationState[] {
  return [...conversations].sort((left, right) => {
    const updatedDelta =
      Date.parse(right.updatedAt) - Date.parse(left.updatedAt);
    if (updatedDelta !== 0) {
      return updatedDelta;
    }

    return Date.parse(right.createdAt) - Date.parse(left.createdAt);
  });
}

function mergeConversationState(
  remote: ConversationSummary[],
  stored: ConversationState[],
): ConversationState[] {
  const storedById = new Map(
    stored.map((conversation) => [conversation.conversationId, conversation]),
  );

  return sortConversations(
    remote.map((summary) => ({
      ...summary,
      messages:
        storedById
          .get(summary.conversationId)
          ?.messages.map((message) => ({ ...message, isStreaming: false })) ??
        [],
    })),
  );
}

function updateConversationById(
  conversations: ConversationState[],
  conversationId: string,
  updater: (conversation: ConversationState) => ConversationState,
): ConversationState[] {
  return sortConversations(
    conversations.map((conversation) =>
      conversation.conversationId === conversationId
        ? updater(conversation)
        : conversation,
    ),
  );
}

function summarizeConversation(conversation: ConversationState): string {
  const latestMessage = [...conversation.messages]
    .reverse()
    .find((message) => message.content.trim().length > 0);

  if (!latestMessage) {
    return "No messages yet";
  }

  const collapsed = latestMessage.content.replace(/\s+/g, " ").trim();
  return collapsed.length <= 84
    ? collapsed
    : `${collapsed.slice(0, 81).trimEnd()}...`;
}

function formatConversationTime(isoDate: string): string {
  const date = new Date(isoDate);
  const now = new Date();
  const sameDay = date.toDateString() === now.toDateString();

  return new Intl.DateTimeFormat(undefined, {
    hour: sameDay ? "numeric" : undefined,
    minute: sameDay ? "2-digit" : undefined,
    month: sameDay ? undefined : "short",
    day: sameDay ? undefined : "numeric",
  }).format(date);
}

function prettyJson(raw: string | undefined): string {
  if (!raw) return "";
  try {
    return JSON.stringify(JSON.parse(raw), null, 2);
  } catch {
    return raw;
  }
}

function formatTokenExpiry(isoDate: string): string {
  return new Intl.DateTimeFormat(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(isoDate));
}

const transcriptBottomThreshold = 96;

function isNearScrollBottom(element: HTMLElement): boolean {
  return (
    element.scrollHeight - element.scrollTop - element.clientHeight <=
    transcriptBottomThreshold
  );
}

function ToolDebugBubble({
  activity,
  onToggle,
}: {
  activity: ToolActivity;
  onToggle: () => void;
}) {
  const [isOpen, setIsOpen] = useState(false);
  const hasArgs = !!activity.argumentsJson;
  const hasResult = !!activity.resultJson;
  if (!hasArgs && !hasResult) return null;

  return (
    <details
      className="tool-debug-bubble"
      onToggle={(event) => {
        setIsOpen(event.currentTarget.open);
        onToggle();
      }}
    >
      <summary className="tool-debug-summary">
        <span className="tool-debug-icon" aria-hidden="true">
          <Settings2 size={13} strokeWidth={1.8} />
        </span>
        <span className="tool-debug-label">{activity.toolName}</span>
        <span className="tool-debug-chevron" aria-hidden="true">
          <ChevronRight size={14} strokeWidth={2} />
        </span>
      </summary>
      {isOpen ? (
        <div className="tool-debug-body">
          {hasArgs && (
            <section className="tool-debug-section">
              <h4 className="tool-debug-section-title">Arguments</h4>
              <pre className="tool-debug-code">
                {prettyJson(activity.argumentsJson)}
              </pre>
            </section>
          )}
          {hasResult && (
            <section className="tool-debug-section">
              <h4 className="tool-debug-section-title">Response</h4>
              <pre className="tool-debug-code">
                {prettyJson(activity.resultJson)}
              </pre>
            </section>
          )}
        </div>
      ) : null}
    </details>
  );
}

export function ChatView({
  session,
  onGetAccessTokens,
  onGetAgentSettings,
  onGetInstructionHistory,
  onGetInstructionVersion,
  onGetSystemInstructions,
  onActivateInstructionVersion,
  onSaveInstructions,
  onStreamPrompt,
  onUpdateAgentSettings,
  onLogout,
  onSessionExpired,
}: ChatViewProps) {
  const [prompt, setPrompt] = useState("");
  const [conversations, setConversations] = useState<ConversationState[]>([]);
  const [activeConversationId, setActiveConversationId] = useState<
    string | null
  >(null);
  const [error, setError] = useState<string | null>(null);
  const [isSending, setIsSending] = useState(false);
  const [skillsEnabled, setSkillsEnabled] = useState(readSkillsEnabled);
  const [isLoadingConversations, setIsLoadingConversations] = useState(true);
  const [isCreatingConversation, setIsCreatingConversation] = useState(false);
  const [deletingConversationId, setDeletingConversationId] = useState<
    string | null
  >(null);
  const [isLoadingAccessTokens, setIsLoadingAccessTokens] = useState(false);
  const [isInstructionsOpen, setIsInstructionsOpen] = useState(false);
  const [isSettingsOpen, setIsSettingsOpen] = useState(false);
  const [accessTokenDebug, setAccessTokenDebug] =
    useState<AccessTokenDebugResponse | null>(null);
  const [accessTokenError, setAccessTokenError] = useState<string | null>(null);
  const [copiedTokenName, setCopiedTokenName] = useState<string | null>(null);
  const abortControllerRef = useRef<AbortController | null>(null);
  const copyFeedbackTimeoutRef = useRef<number | null>(null);
  const transcriptRef = useRef<HTMLElement | null>(null);
  const shouldStickToBottomRef = useRef(true);

  const activeConversation =
    conversations.find(
      (conversation) => conversation.conversationId === activeConversationId,
    ) ?? null;

  const messages = activeConversation?.messages ?? emptyMessages;

  useEffect(() => {
    return () => {
      abortControllerRef.current?.abort();
      if (copyFeedbackTimeoutRef.current !== null) {
        window.clearTimeout(copyFeedbackTimeoutRef.current);
      }
    };
  }, []);

  useLayoutEffect(() => {
    if (shouldStickToBottomRef.current && transcriptRef.current) {
      transcriptRef.current.scrollTop = transcriptRef.current.scrollHeight;
    }
  }, [messages]);

  function scrollTranscriptToBottom() {
    const transcript = transcriptRef.current;
    if (!transcript) {
      return;
    }

    transcript.scrollTop = transcript.scrollHeight;
    shouldStickToBottomRef.current = true;
  }

  function handleTranscriptScroll() {
    const transcript = transcriptRef.current;
    if (!transcript) {
      return;
    }

    shouldStickToBottomRef.current = isNearScrollBottom(transcript);
  }

  function handleToolDebugToggle() {
    if (!shouldStickToBottomRef.current) {
      return;
    }

    requestAnimationFrame(scrollTranscriptToBottom);
  }

  function handleSkillsEnabledChange(enabled: boolean) {
    localStorage.setItem(skillsEnabledStorageKey, String(enabled));
    setSkillsEnabled(enabled);
  }

  useEffect(() => {
    let isDisposed = false;

    async function loadConversations() {
      setIsLoadingConversations(true);
      setError(null);

      try {
        const stored = readStoredChatState(session.sessionId);
        const remote = await listConversations(session.sessionId);
        const merged = mergeConversationState(
          remote,
          stored?.conversations ?? [],
        );
        const hydrated =
          merged.length > 0
            ? merged
            : [
                {
                  ...(await createConversation(session.sessionId)),
                  messages: [],
                },
              ];

        if (isDisposed) {
          return;
        }

        setConversations(hydrated);
        setActiveConversationId((current) => {
          if (
            current &&
            hydrated.some(
              (conversation) => conversation.conversationId === current,
            )
          ) {
            return current;
          }

          if (
            stored?.activeConversationId &&
            hydrated.some(
              (conversation) =>
                conversation.conversationId === stored.activeConversationId,
            )
          ) {
            return stored.activeConversationId;
          }

          return hydrated[0]?.conversationId ?? null;
        });
      } catch (caught) {
        if (isSessionExpiredError(caught)) {
          onSessionExpired();
          return;
        }

        if (!isDisposed) {
          setError(
            caught instanceof Error
              ? caught.message
              : "Failed to load conversations",
          );
        }
      } finally {
        if (!isDisposed) {
          setIsLoadingConversations(false);
        }
      }
    }

    void loadConversations();

    return () => {
      isDisposed = true;
    };
  }, [onSessionExpired, session.sessionId]);

  useEffect(() => {
    if (isLoadingConversations || isSending) {
      return;
    }

    try {
      sessionStorage.setItem(
        buildChatStateStorageKey(session.sessionId),
        JSON.stringify(
          buildPersistedChatState({ activeConversationId, conversations }),
        ),
      );
    } catch {
      sessionStorage.removeItem(buildChatStateStorageKey(session.sessionId));
    }
  }, [
    activeConversationId,
    conversations,
    isLoadingConversations,
    isSending,
    session.sessionId,
  ]);

  async function handleCreateConversation() {
    if (
      isCreatingConversation ||
      isLoadingConversations ||
      deletingConversationId !== null
    ) {
      return false;
    }

    setError(null);
    setIsCreatingConversation(true);

    try {
      const created = await createConversation(session.sessionId);
      const nextConversation: ConversationState = { ...created, messages: [] };
      setConversations((current) => [nextConversation, ...current]);
      setActiveConversationId(created.conversationId);
      setPrompt("");
      return true;
    } catch (caught) {
      if (isSessionExpiredError(caught)) {
        onSessionExpired();
        return false;
      }

      setError(
        caught instanceof Error
          ? caught.message
          : "Failed to create conversation",
      );
      return false;
    } finally {
      setIsCreatingConversation(false);
    }
  }

  async function handleDeleteConversation(conversation: ConversationState) {
    if (
      isSending ||
      isLoadingConversations ||
      isCreatingConversation ||
      deletingConversationId !== null
    ) {
      return;
    }

    const confirmed = window.confirm(
      `Delete “${conversation.title}”? This conversation cannot be recovered.`,
    );
    if (!confirmed) {
      return;
    }

    setError(null);
    setDeletingConversationId(conversation.conversationId);
    let conversationWasDeleted = false;

    try {
      await deleteConversation(session.sessionId, conversation.conversationId);
      conversationWasDeleted = true;

      const remaining = conversations.filter(
        (item) => item.conversationId !== conversation.conversationId,
      );
      setConversations(remaining);

      setActiveConversationId((current) =>
        current === conversation.conversationId
          ? (remaining[0]?.conversationId ?? null)
          : current,
      );

      if (activeConversationId === conversation.conversationId) {
        setPrompt("");
      }

      if (remaining.length === 0) {
        const created = await createConversation(session.sessionId);
        const replacement: ConversationState = { ...created, messages: [] };
        setConversations([replacement]);
        setActiveConversationId(created.conversationId);
      }
    } catch (caught) {
      if (isSessionExpiredError(caught)) {
        onSessionExpired();
        return;
      }

      setError(
        conversationWasDeleted
          ? "The conversation was deleted, but a new conversation could not be created."
          : caught instanceof Error
            ? caught.message
            : "Failed to delete conversation",
      );
    } finally {
      setDeletingConversationId(null);
    }
  }

  async function handleGetAccessTokens() {
    setIsLoadingAccessTokens(true);
    setAccessTokenError(null);

    try {
      setAccessTokenDebug(await onGetAccessTokens());
    } catch (caught) {
      if (isSessionExpiredError(caught)) {
        onSessionExpired();
        return;
      }

      setAccessTokenDebug(null);
      setAccessTokenError(
        caught instanceof Error
          ? caught.message
          : "Failed to load access token",
      );
    } finally {
      setIsLoadingAccessTokens(false);
    }
  }

  async function handleCopyAccessToken(token: AccessTokenDebugItem) {
    try {
      await navigator.clipboard.writeText(token.accessToken);
      setCopiedTokenName(token.name);
      if (copyFeedbackTimeoutRef.current !== null) {
        window.clearTimeout(copyFeedbackTimeoutRef.current);
      }
      copyFeedbackTimeoutRef.current = window.setTimeout(() => {
        setCopiedTokenName(null);
        copyFeedbackTimeoutRef.current = null;
      }, 1800);
    } catch {
      setAccessTokenError("Could not copy the access token to the clipboard.");
    }
  }

  async function handleSend() {
    const trimmedPrompt = prompt.trim();
    if (
      !trimmedPrompt ||
      isSending ||
      deletingConversationId !== null ||
      !activeConversationId
    ) {
      return;
    }

    abortControllerRef.current?.abort();
    const abortController = new AbortController();
    abortControllerRef.current = abortController;

    setError(null);
    setIsSending(true);
    setPrompt("");
    shouldStickToBottomRef.current = true;

    const now = new Date().toISOString();
    const targetConversationId = activeConversationId;
    const assistantMsgId = crypto.randomUUID();

    function stopAssistantStream(fallbackContent?: string) {
      setConversations((current) =>
        updateConversationById(
          current,
          targetConversationId,
          (conversation) => ({
            ...conversation,
            messages: conversation.messages.map((msg) =>
              msg.id === assistantMsgId
                ? {
                    ...msg,
                    content: msg.content || fallbackContent || "",
                    isStreaming: false,
                  }
                : msg,
            ),
          }),
        ),
      );
    }

    setConversations((current) =>
      updateConversationById(current, targetConversationId, (conversation) => ({
        ...conversation,
        title:
          conversation.title === "New conversation"
            ? normalizeConversationTitle(trimmedPrompt)
            : conversation.title,
        updatedAt: now,
        messages: [
          ...conversation.messages,
          {
            id: crypto.randomUUID(),
            role: "user",
            content: trimmedPrompt,
            toolActivities: [],
            isStreaming: false,
          },
          {
            id: assistantMsgId,
            role: "assistant",
            content: "",
            toolActivities: [],
            isStreaming: true,
            skillsEnabled,
          },
        ],
      })),
    );

    try {
      const gen = onStreamPrompt(
        targetConversationId,
        trimmedPrompt,
        skillsEnabled,
        abortController.signal,
      );

      let receivedText = false;
      let streamCompleted = false;
      let streamFailed = false;

      for await (const evt of gen) {
        if (abortController.signal.aborted) break;

        if (evt.eventType === "text_chunk") {
          receivedText = true;
          setConversations((current) =>
            updateConversationById(
              current,
              targetConversationId,
              (conversation) => ({
                ...conversation,
                messages: conversation.messages.map((msg) =>
                  msg.id === assistantMsgId
                    ? { ...msg, content: msg.content + evt.text }
                    : msg,
                ),
              }),
            ),
          );
        } else if (evt.eventType === "tool_call" && evt.tool) {
          const activityId = crypto.randomUUID();
          setConversations((current) =>
            updateConversationById(
              current,
              targetConversationId,
              (conversation) => ({
                ...conversation,
                messages: conversation.messages.map((msg) =>
                  msg.id === assistantMsgId
                    ? {
                        ...msg,
                        toolActivities: [
                          ...msg.toolActivities,
                          {
                            id: activityId,
                            callId: evt.tool!.callId,
                            toolName: evt.tool!.toolName,
                            phase: "calling" as const,
                            summary:
                              evt.tool!.summary ??
                              `Calling ${evt.tool!.toolName}…`,
                            argumentsJson: evt.tool!.argumentsJson,
                          },
                        ],
                      }
                    : msg,
                ),
              }),
            ),
          );
        } else if (evt.eventType === "tool_result" && evt.tool) {
          setConversations((current) =>
            updateConversationById(
              current,
              targetConversationId,
              (conversation) => {
                let matchedResult = false;

                return {
                  ...conversation,
                  messages: conversation.messages.map((msg) =>
                    msg.id === assistantMsgId
                      ? {
                          ...msg,
                          toolActivities: msg.toolActivities.map((activity) => {
                            const matches = evt.tool!.callId
                              ? activity.callId === evt.tool!.callId
                              : activity.toolName === evt.tool!.toolName;
                            if (
                              matchedResult ||
                              activity.phase !== "calling" ||
                              !matches
                            ) {
                              return activity;
                            }

                            matchedResult = true;
                            return {
                              ...activity,
                              phase: "done" as const,
                              summary: evt.tool!.summary ?? activity.summary,
                              resultJson: evt.tool!.resultJson,
                            };
                          }),
                        }
                      : msg,
                  ),
                };
              },
            ),
          );
        } else if (evt.eventType === "done") {
          streamCompleted = true;
          stopAssistantStream();
        } else if (evt.eventType === "error") {
          streamCompleted = true;
          streamFailed = true;
          const errorMessage = evt.text ?? "An error occurred";
          setError(errorMessage);
          stopAssistantStream(errorMessage);
        }
      }

      if (!abortController.signal.aborted && !streamCompleted) {
        const errorMessage =
          "The response stream ended before the agent returned an answer.";
        setError(errorMessage);
        stopAssistantStream(errorMessage);
      } else if (
        !abortController.signal.aborted &&
        streamCompleted &&
        !streamFailed &&
        !receivedText
      ) {
        const errorMessage =
          "The agent completed without returning a visible answer.";
        setError(errorMessage);
        stopAssistantStream(errorMessage);
      }
    } catch (caught) {
      if (isSessionExpiredError(caught)) {
        onSessionExpired();
        return;
      }

      if (!abortController.signal.aborted) {
        const errorMessage =
          caught instanceof Error ? caught.message : "Chat request failed";
        setError(errorMessage);
        stopAssistantStream(errorMessage);
      } else {
        stopAssistantStream();
      }
    } finally {
      if (abortControllerRef.current === abortController) {
        abortControllerRef.current = null;
      }
      setIsSending(false);
    }
  }

  function handleKeyDown(event: React.KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === "Enter" && (event.metaKey || event.ctrlKey)) {
      event.preventDefault();
      void handleSend();
    }
  }

  return (
    <main className="chat-shell">
      <div className="chat-top-region">
        <header className="top-bar">
          <div className="top-bar-context">
            <div className="rail-brand">
              <span className="brand-mark" aria-hidden="true">
                <Layers3 size={19} strokeWidth={1.8} />
              </span>
              <span className="brand-copy">
                <strong>WorkIQ</strong>
                <small>Agent workspace</small>
              </span>
            </div>
            <span className="top-bar-divider" aria-hidden="true" />
            <div className="tenant-heading">
              <p className="eyebrow">
                <Building2 size={12} aria-hidden="true" />
                {session.tenantDisplayName}
              </p>
              <h1>{activeConversation?.title ?? "Conversation"}</h1>
              <p className="active-conversation-label">
                {session.tenantDomain}
              </p>
            </div>
          </div>
          <div className="top-bar-actions">
            <label
              className="skills-toggle"
              title="Toggle Agent Framework skill instructions for new requests"
            >
              <input
                type="checkbox"
                checked={skillsEnabled}
                onChange={(event) =>
                  handleSkillsEnabledChange(event.target.checked)
                }
                disabled={isSending}
              />
              <span className="skills-toggle-track" aria-hidden="true">
                <span className="skills-toggle-thumb" />
              </span>
              <span className="skills-toggle-copy">
                <span>Skills</span>
                <strong>{skillsEnabled ? "On" : "Off"}</strong>
              </span>
            </label>
            <button
              type="button"
              className="secondary-button"
              onClick={() => setIsInstructionsOpen(true)}
            >
              <ScrollText size={15} strokeWidth={1.8} aria-hidden="true" />
              Instructions
            </button>
            <button
              type="button"
              className="secondary-button"
              onClick={() => setIsSettingsOpen(true)}
              disabled={isSending}
            >
              <SlidersHorizontal
                size={15}
                strokeWidth={1.8}
                aria-hidden="true"
              />
              Settings
            </button>
            <button
              type="button"
              className="secondary-button"
              onClick={() => void handleGetAccessTokens()}
              disabled={isLoadingAccessTokens}
            >
              <KeyRound size={15} strokeWidth={1.8} aria-hidden="true" />
              {isLoadingAccessTokens ? "Loading token..." : "Access token"}
            </button>
            <button
              type="button"
              className="secondary-button"
              onClick={onLogout}
            >
              <LogOut size={15} strokeWidth={1.8} aria-hidden="true" />
              Sign out
            </button>
          </div>
        </header>

        {accessTokenDebug || accessTokenError ? (
          <section className="access-token-panel" aria-label="Access tokens">
            <div className="access-token-panel-header">
              <div>
                <p className="eyebrow">Debug token</p>
                <h2>Current access tokens</h2>
              </div>
              <button
                type="button"
                className="secondary-button"
                onClick={() => {
                  setAccessTokenDebug(null);
                  setAccessTokenError(null);
                }}
              >
                <X size={15} aria-hidden="true" />
                Close
              </button>
            </div>
            {accessTokenError ? (
              <p className="error-text">{accessTokenError}</p>
            ) : null}
            {accessTokenDebug ? (
              <div className="access-token-list">
                {accessTokenDebug.tokens.map((token) => (
                  <article key={token.name} className="access-token-card">
                    <div className="access-token-card-header">
                      <div>
                        <h3>{token.name}</h3>
                        <p>{token.resource}</p>
                      </div>
                      <button
                        type="button"
                        className="secondary-button"
                        onClick={() => void handleCopyAccessToken(token)}
                      >
                        {copiedTokenName === token.name ? (
                          <Check size={14} aria-hidden="true" />
                        ) : (
                          <Copy size={14} aria-hidden="true" />
                        )}
                        {copiedTokenName === token.name ? "Copied" : "Copy"}
                      </button>
                    </div>
                    <dl className="access-token-metadata">
                      <div>
                        <dt>Scope</dt>
                        <dd>{token.scope}</dd>
                      </div>
                      <div>
                        <dt>Expires</dt>
                        <dd>{formatTokenExpiry(token.expiresAt)}</dd>
                      </div>
                      <div>
                        <dt>Type</dt>
                        <dd>{token.tokenType}</dd>
                      </div>
                    </dl>
                    <textarea
                      className="access-token-value"
                      value={token.accessToken}
                      title={`${token.name} access token`}
                      readOnly
                      rows={4}
                    />
                  </article>
                ))}
              </div>
            ) : null}
          </section>
        ) : null}
      </div>

      <section className="chat-layout">
        <aside className="conversation-rail" aria-label="Conversations">
          <div className="conversation-rail-header">
            <div>
              <p className="eyebrow">Conversations</p>
              <h2>Workspace threads</h2>
            </div>

            <button
              type="button"
              className="compose-button"
              onClick={() => void handleCreateConversation()}
              disabled={
                isCreatingConversation ||
                isLoadingConversations ||
                deletingConversationId !== null
              }
            >
              <span className="compose-button-icon" aria-hidden="true">
                <Plus size={16} strokeWidth={2.2} />
              </span>
              <span>
                {isCreatingConversation ? "Creating chat..." : "New chat"}
              </span>
            </button>
          </div>

          <div className="conversation-list">
            {isLoadingConversations ? (
              <div className="conversation-empty-state">
                <p>Loading conversations…</p>
              </div>
            ) : conversations.length === 0 ? (
              <div className="conversation-empty-state">
                <p>No conversations yet</p>
              </div>
            ) : (
              conversations.map((conversation) => (
                <div
                  key={conversation.conversationId}
                  className={`conversation-card-row ${
                    conversation.conversationId === activeConversationId
                      ? "active"
                      : ""
                  }`}
                >
                  <button
                    type="button"
                    className={`conversation-card ${
                      conversation.conversationId === activeConversationId
                        ? "active"
                        : ""
                    }`}
                    onClick={() =>
                      setActiveConversationId(conversation.conversationId)
                    }
                  >
                    <span className="conversation-card-title">
                      {conversation.title}
                    </span>
                    <span className="conversation-card-preview">
                      {summarizeConversation(conversation)}
                    </span>
                    <span className="conversation-card-time">
                      {formatConversationTime(conversation.updatedAt)}
                    </span>
                  </button>
                  <button
                    type="button"
                    className="conversation-delete-button"
                    onClick={() => void handleDeleteConversation(conversation)}
                    disabled={
                      isSending ||
                      isLoadingConversations ||
                      isCreatingConversation ||
                      deletingConversationId !== null
                    }
                    aria-label={`Delete ${conversation.title}`}
                    title={`Delete ${conversation.title}`}
                  >
                    <Trash2 size={14} strokeWidth={1.9} aria-hidden="true" />
                  </button>
                </div>
              ))
            )}
          </div>
          <AppFooter />
        </aside>

        <section className="chat-main">
          <section
            className="transcript"
            aria-live="polite"
            ref={transcriptRef}
            onScroll={handleTranscriptScroll}
          >
            {messages.length === 0 ? (
              <div className="empty-state">
                <span className="empty-state-icon" aria-hidden="true">
                  <Sparkles size={22} strokeWidth={1.7} />
                </span>
                <p className="eyebrow">New thread</p>
                <h2>Start a WorkIQ conversation</h2>
                <p>Ask about your organization, calendar, people, or work.</p>
              </div>
            ) : (
              messages.map((message) => (
                <article key={message.id} className={`message ${message.role}`}>
                  <p className="message-role">
                    <span className="message-avatar" aria-hidden="true">
                      {message.role === "user" ? (
                        <UserRound size={13} />
                      ) : (
                        <Bot size={14} />
                      )}
                    </span>
                    {message.role === "user" ? "You" : "Agent"}
                    {message.role === "assistant" &&
                    message.skillsEnabled !== undefined ? (
                      <span
                        className={`skill-mode-badge ${
                          message.skillsEnabled ? "enabled" : "disabled"
                        }`}
                      >
                        Skills {message.skillsEnabled ? "on" : "off"}
                      </span>
                    ) : null}
                  </p>

                  {message.role === "assistant" &&
                  message.isStreaming &&
                  message.content === "" &&
                  message.toolActivities.length === 0 ? (
                    <div className="thinking-indicator" aria-label="Thinking">
                      <span className="thinking-dot" />
                      <span className="thinking-dot" />
                      <span className="thinking-dot" />
                    </div>
                  ) : null}

                  {message.toolActivities.length > 0 ? (
                    <div className="tool-activity-feed">
                      {message.toolActivities.map((ta) => (
                        <div key={ta.id}>
                          <div className={`tool-activity-item ${ta.phase}`}>
                            <span
                              className="tool-activity-icon"
                              aria-hidden="true"
                            >
                              {ta.phase === "calling" ? (
                                <span className="tool-spinner" />
                              ) : (
                                <Check size={13} strokeWidth={2.5} />
                              )}
                            </span>
                            <span className="tool-activity-name">
                              {ta.toolName}
                            </span>
                            <span className="tool-activity-summary">
                              {ta.summary}
                            </span>
                          </div>
                          <ToolDebugBubble
                            activity={ta}
                            onToggle={handleToolDebugToggle}
                          />
                        </div>
                      ))}
                    </div>
                  ) : null}

                  {message.content ? (
                    message.role === "assistant" ? (
                      <div
                        className={`message-markdown ${
                          message.isStreaming ? "streaming-text" : ""
                        }`}
                      >
                        <ReactMarkdown
                          remarkPlugins={[remarkGfm]}
                          components={markdownComponents}
                        >
                          {message.content}
                        </ReactMarkdown>
                        {message.isStreaming ? (
                          <span
                            className="streaming-cursor"
                            aria-hidden="true"
                          />
                        ) : null}
                      </div>
                    ) : (
                      <pre>{message.content}</pre>
                    )
                  ) : null}
                </article>
              ))
            )}
          </section>

          {error ? <p className="error-text">{error}</p> : null}

          <section className="composer" aria-label="Message composer">
            <textarea
              value={prompt}
              onChange={(event) => setPrompt(event.target.value)}
              onKeyDown={handleKeyDown}
              placeholder="Type a request for WorkIQ (⌘↵ to send)"
              rows={3}
              disabled={
                isSending ||
                isLoadingConversations ||
                deletingConversationId !== null ||
                !activeConversationId
              }
            />
            <button
              type="button"
              className="send-button"
              onClick={() => void handleSend()}
              disabled={
                isSending ||
                isLoadingConversations ||
                deletingConversationId !== null ||
                !activeConversationId ||
                !prompt.trim()
              }
            >
              <Send size={16} strokeWidth={2} aria-hidden="true" />
              <span className="send-button-label">
                {isSending ? "Running..." : "Send"}
              </span>
            </button>
          </section>
        </section>
      </section>
      {isInstructionsOpen ? (
        <AgentInstructionsModal
          onClose={() => setIsInstructionsOpen(false)}
          onActivateVersion={onActivateInstructionVersion}
          onCreateConversation={handleCreateConversation}
          onGetHistory={onGetInstructionHistory}
          onGetSystemInstructions={onGetSystemInstructions}
          onGetVersion={onGetInstructionVersion}
          onSaveInstructions={onSaveInstructions}
          onSessionExpired={onSessionExpired}
        />
      ) : null}
      {isSettingsOpen ? (
        <AgentSettingsModal
          onClose={() => setIsSettingsOpen(false)}
          onGetSettings={onGetAgentSettings}
          onUpdateSettings={onUpdateAgentSettings}
          onSessionExpired={onSessionExpired}
        />
      ) : null}
    </main>
  );
}
