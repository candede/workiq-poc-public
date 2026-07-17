import { useEffect, useRef, useState } from "react";
import ReactMarkdown from "react-markdown";
import {
  Check,
  Clock3,
  Copy,
  FileText,
  History,
  MessageSquarePlus,
  PencilLine,
  RefreshCw,
  Save,
  X,
} from "lucide-react";
import {
  isSessionExpiredError,
  type AgentInstructionHistoryItem,
  type AgentInstructionHistoryResponse,
  type AgentInstructionVersionResponse,
  type AgentInstructionsResponse,
} from "../api/client";

type AgentInstructionsModalProps = {
  onClose: () => void;
  onGetSystemInstructions: (
    signal: AbortSignal,
  ) => Promise<AgentInstructionsResponse>;
  onGetHistory: (
    signal: AbortSignal,
  ) => Promise<AgentInstructionHistoryResponse>;
  onGetVersion: (
    versionId: string,
    signal: AbortSignal,
  ) => Promise<AgentInstructionVersionResponse>;
  onSaveInstructions: (
    template: string,
    signal: AbortSignal,
  ) => Promise<AgentInstructionsResponse>;
  onActivateVersion: (
    versionId: string,
    signal: AbortSignal,
  ) => Promise<AgentInstructionsResponse>;
  onCreateConversation: () => Promise<boolean>;
  onSessionExpired: () => void;
};

type InstructionsView = "editor" | "history";
type MarkdownDisplayMode = "formatted" | "raw";

function formatVersionDate(value: string): string {
  return new Intl.DateTimeFormat(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(new Date(value));
}

function toActiveVersion(
  response: AgentInstructionsResponse,
): AgentInstructionVersionResponse {
  return {
    versionId: response.versionId,
    template: response.template,
    instructions: response.instructions,
    createdAt: response.createdAt,
    isActive: true,
  };
}

export function AgentInstructionsModal({
  onClose,
  onActivateVersion,
  onCreateConversation,
  onGetHistory,
  onGetSystemInstructions,
  onGetVersion,
  onSaveInstructions,
  onSessionExpired,
}: AgentInstructionsModalProps) {
  const dialogRef = useRef<HTMLDialogElement | null>(null);
  const mutationControllerRef = useRef<AbortController | null>(null);
  const versionControllerRef = useRef<AbortController | null>(null);
  const copyFeedbackTimeoutRef = useRef<number | null>(null);
  const [current, setCurrent] = useState<AgentInstructionsResponse | null>(
    null,
  );
  const [history, setHistory] = useState<AgentInstructionHistoryItem[]>([]);
  const [draft, setDraft] = useState("");
  const [view, setView] = useState<InstructionsView>("editor");
  const [markdownDisplayMode, setMarkdownDisplayMode] =
    useState<MarkdownDisplayMode>("formatted");
  const [selectedVersion, setSelectedVersion] =
    useState<AgentInstructionVersionResponse | null>(null);
  const [selectedVersionId, setSelectedVersionId] = useState<string | null>(
    null,
  );
  const [loadError, setLoadError] = useState<string | null>(null);
  const [operationError, setOperationError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isLoadingVersion, setIsLoadingVersion] = useState(false);
  const [isMutating, setIsMutating] = useState(false);
  const [isCopied, setIsCopied] = useState(false);
  const [hasChangedVersion, setHasChangedVersion] = useState(false);
  const [loadAttempt, setLoadAttempt] = useState(0);
  const isDirty = current !== null && draft !== current.template;
  const visibleTemplate =
    view === "history"
      ? isLoadingVersion
        ? ""
        : (selectedVersion?.template ?? "")
      : draft;

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog && !dialog.open) dialog.showModal();
  }, []);

  useEffect(() => {
    let isDisposed = false;
    const abortController = new AbortController();

    async function loadInstructions() {
      setIsLoading(true);
      setLoadError(null);
      try {
        const [response, historyResponse] = await Promise.all([
          onGetSystemInstructions(abortController.signal),
          onGetHistory(abortController.signal),
        ]);
        if (!isDisposed) {
          setCurrent(response);
          setDraft(response.template);
          setHistory(historyResponse.items);
          setSelectedVersionId(response.versionId);
          setSelectedVersion(toActiveVersion(response));
        }
      } catch (caught) {
        if (isDisposed) return;
        if (isSessionExpiredError(caught)) {
          onSessionExpired();
          return;
        }
        setCurrent(null);
        setHistory([]);
        setLoadError(
          caught instanceof Error
            ? caught.message
            : "Failed to load system instructions",
        );
      } finally {
        if (!isDisposed) setIsLoading(false);
      }
    }

    void loadInstructions();
    return () => {
      isDisposed = true;
      abortController.abort();
    };
  }, [loadAttempt, onGetHistory, onGetSystemInstructions, onSessionExpired]);

  useEffect(() => {
    return () => {
      mutationControllerRef.current?.abort();
      versionControllerRef.current?.abort();
      if (copyFeedbackTimeoutRef.current !== null) {
        window.clearTimeout(copyFeedbackTimeoutRef.current);
      }
    };
  }, []);

  function handleOperationFailure(caught: unknown, fallback: string) {
    if (isSessionExpiredError(caught)) {
      onSessionExpired();
      return;
    }
    if (caught instanceof DOMException && caught.name === "AbortError") return;
    setOperationError(caught instanceof Error ? caught.message : fallback);
  }

  function confirmDiscardDraft(): boolean {
    return (
      !isDirty || window.confirm("Discard the unsaved instruction changes?")
    );
  }

  function handleClose() {
    if (!isMutating && confirmDiscardDraft()) onClose();
  }

  async function refreshHistory(signal: AbortSignal) {
    const response = await onGetHistory(signal);
    setHistory(response.items);
  }

  async function handleCopy() {
    if (!visibleTemplate) return;
    if (copyFeedbackTimeoutRef.current !== null) {
      window.clearTimeout(copyFeedbackTimeoutRef.current);
    }
    setIsCopied(false);
    setOperationError(null);
    try {
      await navigator.clipboard.writeText(visibleTemplate);
      setIsCopied(true);
      copyFeedbackTimeoutRef.current = window.setTimeout(() => {
        setIsCopied(false);
        copyFeedbackTimeoutRef.current = null;
      }, 1800);
    } catch {
      setOperationError("Could not copy the template to the clipboard.");
    }
  }

  async function handleSave() {
    if (!draft.trim() || isMutating || mutationControllerRef.current) return;
    versionControllerRef.current?.abort();
    const controller = new AbortController();
    mutationControllerRef.current = controller;
    setIsMutating(true);
    setOperationError(null);
    try {
      const response = await onSaveInstructions(draft, controller.signal);
      setCurrent(response);
      setDraft(response.template);
      setSelectedVersionId(response.versionId);
      setSelectedVersion(toActiveVersion(response));
      setHasChangedVersion(true);
      try {
        await refreshHistory(controller.signal);
      } catch (caught) {
        handleOperationFailure(
          caught,
          "The instructions were saved, but history could not be refreshed",
        );
      }
    } catch (caught) {
      handleOperationFailure(caught, "Failed to save system instructions");
    } finally {
      if (mutationControllerRef.current === controller) {
        setIsMutating(false);
        mutationControllerRef.current = null;
      }
    }
  }

  async function handleSelectVersion(versionId: string) {
    if (isMutating) return;
    versionControllerRef.current?.abort();
    const controller = new AbortController();
    versionControllerRef.current = controller;
    setSelectedVersionId(versionId);
    setSelectedVersion(null);
    setIsLoadingVersion(true);
    setOperationError(null);
    try {
      setSelectedVersion(await onGetVersion(versionId, controller.signal));
    } catch (caught) {
      handleOperationFailure(caught, "Failed to load the instruction version");
    } finally {
      if (versionControllerRef.current === controller) {
        setIsLoadingVersion(false);
        versionControllerRef.current = null;
      }
    }
  }

  async function handleActivate(versionId: string) {
    if (!confirmDiscardDraft() || isMutating || mutationControllerRef.current) {
      return;
    }
    versionControllerRef.current?.abort();
    const controller = new AbortController();
    mutationControllerRef.current = controller;
    setIsMutating(true);
    setOperationError(null);
    try {
      const response = await onActivateVersion(versionId, controller.signal);
      setCurrent(response);
      setDraft(response.template);
      setSelectedVersionId(response.versionId);
      setSelectedVersion(toActiveVersion(response));
      setHasChangedVersion(true);
      setHistory((items) =>
        items.map((item) => ({
          ...item,
          isActive: item.versionId === response.versionId,
        })),
      );
      try {
        await refreshHistory(controller.signal);
      } catch (caught) {
        handleOperationFailure(
          caught,
          "The version was activated, but history could not be refreshed",
        );
      }
    } catch (caught) {
      handleOperationFailure(
        caught,
        "Failed to activate the instruction version",
      );
    } finally {
      if (mutationControllerRef.current === controller) {
        setIsMutating(false);
        mutationControllerRef.current = null;
      }
    }
  }

  function handleEditAsNew() {
    if (!selectedVersion || !confirmDiscardDraft()) return;
    setDraft(selectedVersion.template);
    setView("editor");
    setOperationError(null);
  }

  async function handleNewConversation() {
    if (!confirmDiscardDraft()) return;
    if (await onCreateConversation()) {
      onClose();
    } else {
      setOperationError("Could not create a new conversation.");
    }
  }

  function handleDialogClick(event: React.MouseEvent<HTMLDialogElement>) {
    const bounds = event.currentTarget.getBoundingClientRect();
    const clickedOutside =
      event.clientX < bounds.left ||
      event.clientX > bounds.right ||
      event.clientY < bounds.top ||
      event.clientY > bounds.bottom;
    if (clickedOutside) handleClose();
  }

  return (
    <dialog
      ref={dialogRef}
      className="instructions-dialog"
      aria-labelledby="instructions-dialog-title"
      onCancel={(event) => {
        event.preventDefault();
        handleClose();
      }}
      onClick={handleDialogClick}
    >
      <header className="instructions-dialog-header">
        <div className="instructions-dialog-heading">
          <span className="instructions-dialog-icon" aria-hidden="true">
            <FileText size={20} strokeWidth={1.8} />
          </span>
          <div>
            <p className="eyebrow">Agent configuration</p>
            <h2 id="instructions-dialog-title">System instructions</h2>
          </div>
        </div>
        <button
          type="button"
          className="instructions-dialog-close"
          onClick={handleClose}
          disabled={isMutating}
          aria-label="Close system instructions"
          title="Close"
        >
          <X size={18} strokeWidth={1.9} aria-hidden="true" />
        </button>
      </header>

      <div className="instructions-dialog-meta">
        <div
          className="instructions-tabs"
          role="tablist"
          aria-label="Instruction views"
        >
          <button
            type="button"
            role="tab"
            aria-selected={view === "editor"}
            className={view === "editor" ? "active" : ""}
            onClick={() => setView("editor")}
            disabled={isMutating}
          >
            <PencilLine size={14} aria-hidden="true" />
            Editor
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={view === "history"}
            className={view === "history" ? "active" : ""}
            onClick={() => setView("history")}
            disabled={isMutating}
          >
            <History size={14} aria-hidden="true" />
            History
          </button>
        </div>
        <div className="instructions-meta-actions">
          <fieldset className="instructions-format-toggle">
            <legend className="sr-only">Markdown display</legend>
            <label>
              <input
                type="radio"
                name="instructions-markdown-display"
                value="formatted"
                checked={markdownDisplayMode === "formatted"}
                onChange={() => setMarkdownDisplayMode("formatted")}
              />
              <span>Formatted</span>
            </label>
            <label>
              <input
                type="radio"
                name="instructions-markdown-display"
                value="raw"
                checked={markdownDisplayMode === "raw"}
                onChange={() => setMarkdownDisplayMode("raw")}
              />
              <span>Raw</span>
            </label>
          </fieldset>
          {current ? (
            <span className="instructions-version-count">
              {current.historyCount} / {current.historyLimit}
            </span>
          ) : null}
        </div>
      </div>

      <div className="instructions-dialog-content">
        {isLoading ? (
          <div className="instructions-loading" role="status">
            <span className="instructions-loading-line long" />
            <span className="instructions-loading-line" />
            <span className="instructions-loading-line short" />
            <span className="sr-only">Loading system instructions</span>
          </div>
        ) : loadError ? (
          <div className="instructions-error" role="alert">
            <p>{loadError}</p>
            <button
              type="button"
              className="secondary-button"
              onClick={() => setLoadAttempt((attempt) => attempt + 1)}
            >
              <RefreshCw size={14} strokeWidth={1.9} aria-hidden="true" />
              Try again
            </button>
          </div>
        ) : current && view === "editor" ? (
          <section
            className="instructions-editor"
            aria-label="Instruction editor"
          >
            <div className="instructions-editor-toolbar">
              <span>
                <span className="instructions-status-dot" aria-hidden="true" />
                Active since {formatVersionDate(current.createdAt)}
              </span>
              {isDirty ? <strong>Unsaved changes</strong> : <span>Saved</span>}
            </div>
            {markdownDisplayMode === "raw" ? (
              <textarea
                className="instructions-template-input"
                value={draft}
                onChange={(event) => setDraft(event.target.value)}
                spellCheck={false}
                aria-label="Raw system instruction Markdown"
                disabled={isMutating}
              />
            ) : (
              <div
                className="instructions-markdown-preview"
                aria-label="Formatted system instructions"
              >
                <ReactMarkdown>{draft}</ReactMarkdown>
              </div>
            )}
          </section>
        ) : current ? (
          <div className="instructions-history-layout">
            <ol
              className="instructions-history-list"
              aria-label="Instruction history"
            >
              {history.map((item) => (
                <li key={item.versionId}>
                  <button
                    type="button"
                    className={
                      selectedVersionId === item.versionId ? "selected" : ""
                    }
                    onClick={() => void handleSelectVersion(item.versionId)}
                    disabled={isMutating}
                  >
                    <span className="instructions-history-date">
                      <Clock3 size={13} aria-hidden="true" />
                      {formatVersionDate(item.createdAt)}
                    </span>
                    <span className="instructions-history-preview">
                      {item.preview}
                    </span>
                    {item.isActive ? (
                      <span className="instructions-active-label">Active</span>
                    ) : null}
                  </button>
                </li>
              ))}
            </ol>
            <section
              className="instructions-version-detail"
              aria-label="Selected instruction version"
            >
              {isLoadingVersion ? (
                <div className="instructions-loading" role="status">
                  <span className="instructions-loading-line long" />
                  <span className="instructions-loading-line" />
                </div>
              ) : selectedVersion ? (
                <>
                  <div className="instructions-version-heading">
                    <strong>
                      {formatVersionDate(selectedVersion.createdAt)}
                    </strong>
                    <div>
                      <button
                        type="button"
                        className="secondary-button"
                        onClick={handleEditAsNew}
                      >
                        <PencilLine size={14} aria-hidden="true" />
                        Edit as new
                      </button>
                      <button
                        type="button"
                        onClick={() =>
                          void handleActivate(selectedVersion.versionId)
                        }
                        disabled={selectedVersion.isActive || isMutating}
                      >
                        <Check size={14} aria-hidden="true" />
                        {selectedVersion.isActive ? "Active" : "Activate"}
                      </button>
                    </div>
                  </div>
                  {markdownDisplayMode === "raw" ? (
                    <pre className="instructions-code">
                      {selectedVersion.template}
                    </pre>
                  ) : (
                    <div
                      className="instructions-markdown-preview"
                      aria-label="Formatted instruction version"
                    >
                      <ReactMarkdown>{selectedVersion.template}</ReactMarkdown>
                    </div>
                  )}
                </>
              ) : (
                <p className="instructions-history-empty">
                  Select a history item.
                </p>
              )}
            </section>
          </div>
        ) : null}
        {operationError ? (
          <p className="instructions-operation-error" role="alert">
            {operationError}
          </p>
        ) : null}
      </div>

      <footer className="instructions-dialog-footer">
        <span className="sr-only" aria-live="polite">
          {isCopied ? "System instruction template copied." : ""}
        </span>
        {hasChangedVersion ? (
          <button
            type="button"
            className="secondary-button"
            onClick={() => void handleNewConversation()}
            disabled={isMutating}
          >
            <MessageSquarePlus size={15} aria-hidden="true" />
            New conversation
          </button>
        ) : (
          <span />
        )}
        <div className="instructions-dialog-actions">
          <button
            type="button"
            className="secondary-button"
            onClick={() => void handleCopy()}
            disabled={!visibleTemplate}
          >
            {isCopied ? (
              <Check size={15} strokeWidth={2.2} aria-hidden="true" />
            ) : (
              <Copy size={15} strokeWidth={1.9} aria-hidden="true" />
            )}
            {isCopied ? "Copied" : "Copy template"}
          </button>
          <button
            type="button"
            className="secondary-button"
            onClick={handleClose}
            disabled={isMutating}
          >
            Close
          </button>
          <button
            type="button"
            onClick={() => void handleSave()}
            disabled={view !== "editor" || !draft.trim() || isMutating}
          >
            <Save size={15} aria-hidden="true" />
            {isMutating ? "Saving..." : "Save new version"}
          </button>
        </div>
      </footer>
    </dialog>
  );
}
