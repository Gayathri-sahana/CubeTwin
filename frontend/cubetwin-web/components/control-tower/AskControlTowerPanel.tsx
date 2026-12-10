"use client";

import { useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { ArrowUpRight, Loader2, MessageSquare, Send } from "lucide-react";
import { askControlTowerAi } from "@/lib/api/control-tower";
import type {
  ControlTowerAskResponse,
  ControlTowerConversationMessage,
} from "@/lib/types/control-tower";

type ChatTurn = {
  id: string;
  role: "user" | "assistant";
  content: string;
  meta?: ControlTowerAskResponse;
};

const QUICK_PROMPTS = [
  "Summarize current operational bottlenecks",
  "Which trucks are available and what is their capacity?",
  "Which parcels need measurement verification or truck assignment?",
];

export default function AskControlTowerPanel() {
  const nextTurnIdRef = useRef(0);
  const [turns, setTurns] = useState<ChatTurn[]>([]);
  const [question, setQuestion] = useState("");
  const [asking, setAsking] = useState(false);
  const [error, setError] = useState("");

  async function submitQuestion(text: string) {
    const trimmed = text.trim();
    if (!trimmed || asking) return;

    const userTurn: ChatTurn = {
      id: `u-${++nextTurnIdRef.current}`,
      role: "user",
      content: trimmed,
    };

    const history: ControlTowerConversationMessage[] = turns.map((t) => ({
      role: t.role,
      content: t.content,
    }));

    setTurns((prev) => [...prev, userTurn]);
    setQuestion("");
    setAsking(true);
    setError("");

    try {
      const res = await askControlTowerAi({ question: trimmed, history });
      setTurns((prev) => [
        ...prev,
        {
          id: `a-${++nextTurnIdRef.current}`,
          role: "assistant",
          content: res.answer,
          meta: res,
        },
      ]);
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : "Could not reach Control Tower AI assistant.",
      );
    } finally {
      setAsking(false);
    }
  }

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    void submitQuestion(question);
  }

  return (
    <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-slate-100 pb-4">
        <div className="flex items-start gap-3">
          <div className="rounded-lg bg-slate-900 p-2.5 text-white">
            <MessageSquare className="h-5 w-5" />
          </div>
          <div>
            <h2 className="text-base font-semibold text-slate-900">
              Ask Control Tower AI
            </h2>
            <p className="mt-0.5 text-xs text-slate-500">
              Ask about parcels, trucks, loading plans, exceptions, and hub
              health. Answers are grounded in live Supabase records (advisory
              only).
            </p>
          </div>
        </div>
        {turns.length > 0 && (
          <button
            type="button"
            onClick={() => {
              setTurns([]);
              setError("");
            }}
            className="rounded-md border border-slate-200 px-2.5 py-1 text-xs font-medium text-slate-600 hover:bg-slate-50"
          >
            Clear chat
          </button>
        )}
      </div>

      {/* Quick Prompt Chips */}
      <div className="mt-3 flex flex-wrap gap-2">
        {QUICK_PROMPTS.map((prompt) => (
          <button
            key={prompt}
            type="button"
            disabled={asking}
            onClick={() => void submitQuestion(prompt)}
            className="rounded-full border border-slate-200 bg-slate-50 px-3 py-1 text-xs text-slate-700 hover:border-blue-300 hover:bg-blue-50 hover:text-blue-800 disabled:opacity-60"
          >
            {prompt}
          </button>
        ))}
      </div>

      {/* Conversation History */}
      <div className="mt-4 max-h-80 space-y-3 overflow-y-auto rounded-lg border border-slate-200 bg-slate-50/60 p-4">
        {turns.length === 0 ? (
          <p className="text-center text-xs text-slate-500 py-4">
            Ask a question below or pick a quick prompt to query live Control
            Tower operations.
          </p>
        ) : (
          turns.map((turn) => (
            <div
              key={turn.id}
              className={`rounded-lg p-3 text-sm ${
                turn.role === "user"
                  ? "ml-auto max-w-xl bg-blue-600 text-white"
                  : "mr-auto max-w-3xl border border-slate-200 bg-white text-slate-800"
              }`}
            >
              <p className="leading-relaxed whitespace-pre-wrap">
                {turn.content}
              </p>

              {turn.meta && (
                <div className="mt-2.5 space-y-2 border-t border-slate-100 pt-2 text-xs">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="inline-block rounded-full bg-slate-100 px-2 py-0.5 text-[10px] font-medium text-slate-600">
                      {turn.meta.isLlmGenerated
                        ? `${turn.meta.provider} · ${turn.meta.model}`
                        : "Deterministic Fallback"}
                    </span>
                    <span className="text-[10px] text-slate-400">
                      Advisory only — no operational changes were executed
                    </span>
                  </div>

                  {turn.meta.supportingFacts.length > 0 && (
                    <div>
                      <p className="font-semibold text-slate-700">
                        Supporting Facts:
                      </p>
                      <ul className="mt-0.5 space-y-0.5 text-slate-600">
                        {turn.meta.supportingFacts.map((f, i) => (
                          <li key={i}>• {f}</li>
                        ))}
                      </ul>
                    </div>
                  )}

                  {turn.meta.unavailableDataNotes.length > 0 && (
                    <div className="rounded bg-amber-50/70 p-2 text-amber-900">
                      <p className="font-semibold">Unavailable Data:</p>
                      <ul className="mt-0.5 space-y-0.5">
                        {turn.meta.unavailableDataNotes.map((n, i) => (
                          <li key={i}>• {n}</li>
                        ))}
                      </ul>
                    </div>
                  )}

                  {turn.meta.suggestedRoutes.length > 0 && (
                    <div className="flex flex-wrap gap-1.5 pt-1">
                      {turn.meta.suggestedRoutes.map((route) => (
                        <Link
                          key={route}
                          href={route}
                          className="inline-flex items-center gap-1 rounded border border-blue-200 bg-blue-50 px-2 py-0.5 text-[11px] font-medium text-blue-700 hover:bg-blue-100"
                        >
                          {route}
                          <ArrowUpRight className="h-3 w-3" />
                        </Link>
                      ))}
                    </div>
                  )}
                </div>
              )}
            </div>
          ))
        )}

        {asking && (
          <div className="flex items-center gap-2 text-xs text-slate-500">
            <Loader2 className="h-3.5 w-3.5 animate-spin text-blue-600" />
            Querying Control Tower context...
          </div>
        )}
      </div>

      {error && (
        <p className="mt-2 text-xs text-red-700" role="alert">
          {error}
        </p>
      )}

      <form onSubmit={handleSubmit} className="mt-3 flex gap-2">
        <input
          type="text"
          value={question}
          onChange={(e) => setQuestion(e.target.value)}
          placeholder="Ask about parcels, trucks, loading plans, or active exceptions..."
          disabled={asking}
          className="flex-1 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500 disabled:bg-slate-50"
        />
        <button
          type="submit"
          disabled={asking || question.trim().length < 2}
          className="inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:opacity-60"
        >
          <Send className="h-4 w-4" />
          Ask
        </button>
      </form>
    </section>
  );
}
