import { useEffect, useRef, useState } from "react";
import { RefreshCw, RotateCcw, Save, SlidersHorizontal, X } from "lucide-react";
import {
  isSessionExpiredError,
  type AgentRuntimeSettingsResponse,
  type AgentRuntimeSettingsValues,
} from "../api/client";

type AgentSettingsModalProps = {
  onClose: () => void;
  onGetSettings: (signal: AbortSignal) => Promise<AgentRuntimeSettingsResponse>;
  onUpdateSettings: (
    settings: AgentRuntimeSettingsValues,
    signal: AbortSignal,
  ) => Promise<AgentRuntimeSettingsResponse>;
  onSessionExpired: () => void;
};

function bytesToKibibytes(bytes: number): number {
  return bytes / 1024;
}

function kibibytesToBytes(kibibytes: number): number {
  return Math.round(kibibytes * 1024);
}

function isIntegerWithinRange(
  value: number,
  range: { minimum: number; maximum: number },
): boolean {
  return (
    Number.isInteger(value) && value >= range.minimum && value <= range.maximum
  );
}

export function AgentSettingsModal({
  onClose,
  onGetSettings,
  onUpdateSettings,
  onSessionExpired,
}: AgentSettingsModalProps) {
  const dialogRef = useRef<HTMLDialogElement | null>(null);
  const [settings, setSettings] = useState<AgentRuntimeSettingsResponse | null>(
    null,
  );
  const [draft, setDraft] = useState<AgentRuntimeSettingsValues | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [isSaving, setIsSaving] = useState(false);
  const [loadAttempt, setLoadAttempt] = useState(0);
  const saveAbortControllerRef = useRef<AbortController | null>(null);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog && !dialog.open) {
      dialog.showModal();
    }

    return () => saveAbortControllerRef.current?.abort();
  }, []);

  useEffect(() => {
    const abortController = new AbortController();
    let isDisposed = false;

    onGetSettings(abortController.signal).then(
      (response) => {
        if (isDisposed) return;
        setSettings(response);
        setDraft(response.current);
        setIsLoading(false);
      },
      (caught: unknown) => {
        if (isDisposed) return;
        if (isSessionExpiredError(caught)) {
          onSessionExpired();
          return;
        }

        setError(
          caught instanceof Error ? caught.message : "Failed to load settings",
        );
        setIsLoading(false);
      },
    );

    return () => {
      isDisposed = true;
      abortController.abort();
    };
  }, [loadAttempt, onGetSettings, onSessionExpired]);

  function updateDraft(
    property: keyof AgentRuntimeSettingsValues,
    value: number,
  ) {
    setDraft((current) =>
      current ? { ...current, [property]: value } : current,
    );
  }

  async function handleSave() {
    if (!draft || !isDraftValid || isSaving) return;

    const abortController = new AbortController();
    saveAbortControllerRef.current = abortController;
    setIsSaving(true);
    setError(null);
    try {
      const response = await onUpdateSettings(draft, abortController.signal);
      setSettings(response);
      setDraft(response.current);
    } catch (caught) {
      if (abortController.signal.aborted) return;
      if (isSessionExpiredError(caught)) {
        onSessionExpired();
        return;
      }

      setError(
        caught instanceof Error ? caught.message : "Failed to save settings",
      );
    } finally {
      if (!abortController.signal.aborted) {
        setIsSaving(false);
      }
      if (saveAbortControllerRef.current === abortController) {
        saveAbortControllerRef.current = null;
      }
    }
  }

  function handleDialogClick(event: React.MouseEvent<HTMLDialogElement>) {
    const bounds = event.currentTarget.getBoundingClientRect();
    if (
      event.clientX < bounds.left ||
      event.clientX > bounds.right ||
      event.clientY < bounds.top ||
      event.clientY > bounds.bottom
    ) {
      onClose();
    }
  }

  const isDraftValid =
    !!settings &&
    !!draft &&
    isIntegerWithinRange(
      draft.maxModelSchemaPayloadBytes,
      settings.limits.maxModelSchemaPayloadBytes,
    ) &&
    isIntegerWithinRange(
      draft.maxStreamToolPayloadBytes,
      settings.limits.maxStreamToolPayloadBytes,
    ) &&
    isIntegerWithinRange(
      draft.streamBufferCapacity,
      settings.limits.streamBufferCapacity,
    );
  const hasChanges =
    !!settings &&
    !!draft &&
    (settings.current.maxModelSchemaPayloadBytes !==
      draft.maxModelSchemaPayloadBytes ||
      settings.current.maxStreamToolPayloadBytes !==
        draft.maxStreamToolPayloadBytes ||
      settings.current.streamBufferCapacity !== draft.streamBufferCapacity);

  return (
    <dialog
      ref={dialogRef}
      className="settings-dialog"
      aria-labelledby="settings-dialog-title"
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClick={handleDialogClick}
    >
      <header className="settings-dialog-header">
        <div className="settings-dialog-heading">
          <span className="settings-dialog-icon" aria-hidden="true">
            <SlidersHorizontal size={20} strokeWidth={1.8} />
          </span>
          <div>
            <p className="eyebrow">Agent configuration</p>
            <h2 id="settings-dialog-title">Runtime safeguards</h2>
          </div>
        </div>
        <button
          type="button"
          className="settings-dialog-close"
          onClick={onClose}
          aria-label="Close runtime settings"
          title="Close"
          autoFocus
        >
          <X size={18} strokeWidth={1.9} aria-hidden="true" />
        </button>
      </header>

      {settings ? <p className="settings-scope">{settings.scope}</p> : null}

      <div className="settings-dialog-content">
        {isLoading ? (
          <div className="settings-loading" role="status">
            Loading runtime settings...
          </div>
        ) : error && !settings ? (
          <div className="settings-error" role="alert">
            <p>{error}</p>
            <button
              type="button"
              className="secondary-button"
              onClick={() => {
                setIsLoading(true);
                setError(null);
                setLoadAttempt((attempt) => attempt + 1);
              }}
            >
              <RefreshCw size={14} strokeWidth={1.9} aria-hidden="true" />
              Try again
            </button>
          </div>
        ) : settings && draft ? (
          <div className="settings-form">
            <label className="settings-field">
              <span>
                <strong>Model schema payload</strong>
                <small>
                  Caps get_schema results returned to the model to prevent one
                  OpenAPI response from exhausting its context.
                </small>
              </span>
              <span className="settings-input-group">
                <input
                  type="number"
                  value={bytesToKibibytes(draft.maxModelSchemaPayloadBytes)}
                  min={bytesToKibibytes(
                    settings.limits.maxModelSchemaPayloadBytes.minimum,
                  )}
                  max={bytesToKibibytes(
                    settings.limits.maxModelSchemaPayloadBytes.maximum,
                  )}
                  step={1}
                  onChange={(event) => {
                    const value = event.currentTarget.valueAsNumber;
                    if (Number.isFinite(value)) {
                      updateDraft(
                        "maxModelSchemaPayloadBytes",
                        kibibytesToBytes(value),
                      );
                    }
                  }}
                />
                <span>KiB</span>
              </span>
            </label>

            <label className="settings-field">
              <span>
                <strong>Browser tool diagnostics</strong>
                <small>
                  Caps each tool argument or result sent to the UI, keeping
                  large schemas from blocking rendering and input.
                </small>
              </span>
              <span className="settings-input-group">
                <input
                  type="number"
                  value={bytesToKibibytes(draft.maxStreamToolPayloadBytes)}
                  min={bytesToKibibytes(
                    settings.limits.maxStreamToolPayloadBytes.minimum,
                  )}
                  max={bytesToKibibytes(
                    settings.limits.maxStreamToolPayloadBytes.maximum,
                  )}
                  step={1}
                  onChange={(event) => {
                    const value = event.currentTarget.valueAsNumber;
                    if (Number.isFinite(value)) {
                      updateDraft(
                        "maxStreamToolPayloadBytes",
                        kibibytesToBytes(value),
                      );
                    }
                  }}
                />
                <span>KiB</span>
              </span>
            </label>

            <label className="settings-field">
              <span>
                <strong>Pending stream events</strong>
                <small>
                  Bounds queued server-sent events so slow clients apply
                  backpressure instead of growing backend memory.
                </small>
              </span>
              <span className="settings-input-group">
                <input
                  type="number"
                  value={draft.streamBufferCapacity}
                  min={settings.limits.streamBufferCapacity.minimum}
                  max={settings.limits.streamBufferCapacity.maximum}
                  step={1}
                  onChange={(event) => {
                    const value = event.currentTarget.valueAsNumber;
                    if (Number.isFinite(value)) {
                      updateDraft("streamBufferCapacity", value);
                    }
                  }}
                />
                <span>events</span>
              </span>
            </label>
          </div>
        ) : null}
      </div>

      <footer className="settings-dialog-footer">
        <div>
          {error && settings ? (
            <p className="settings-save-error" role="alert">
              {error}
            </p>
          ) : null}
        </div>
        <div className="settings-dialog-actions">
          <button
            type="button"
            className="secondary-button"
            onClick={() => setDraft(settings?.configuredDefaults ?? null)}
            disabled={!settings || isSaving}
          >
            <RotateCcw size={14} strokeWidth={1.9} aria-hidden="true" />
            Restore configured
          </button>
          <button
            type="button"
            onClick={() => void handleSave()}
            disabled={!hasChanges || !isDraftValid || isSaving}
          >
            <Save size={15} strokeWidth={1.9} aria-hidden="true" />
            {isSaving ? "Saving..." : "Save changes"}
          </button>
        </div>
      </footer>
    </dialog>
  );
}
