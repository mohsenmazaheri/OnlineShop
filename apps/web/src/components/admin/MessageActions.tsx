"use client";

import { useRouter } from "next/navigation";
import { type FormEvent } from "react";
import { FormAlert } from "@/components/account/FormParts";
import { useApiForm } from "@/components/account/useApiForm";
import { Button } from "@/components/ui/Button";
import type { ErrorTexts } from "@/lib/account/problems";

type Status = "New" | "Answered" | "Closed";

/** The answer to a contact message: emailed to the sender, kept only when it went out. */
export function ContactReplyForm({ id, label, send, errors }: { id: string; label: string; send: string; errors: ErrorTexts }) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(errors);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    const body = String(new FormData(form).get("body") ?? "").trim();
    if (!(await submit(`/api/v1/admin/messages/${id}/reply`, { body })).ok) return;
    form.reset();
    router.refresh();
  }

  return (
    <form method="post" onSubmit={onSubmit} className="flex flex-col gap-2" noValidate>
      {formError && <FormAlert kind="error">{formError}</FormAlert>}
      <label htmlFor="reply-body" className="text-sm font-medium">
        {label}
      </label>
      <textarea
        id="reply-body"
        name="body"
        required
        maxLength={4000}
        rows={6}
        className="rounded-xl border border-border bg-surface px-3 py-2 text-base outline-none focus:border-primary focus:ring-2 focus:ring-primary/30"
      />
      <div>
        <Button type="submit" disabled={busy} aria-busy={busy}>
          {send}
        </Button>
      </div>
    </form>
  );
}

/** Moves a contact message to another status (close it, or mark it new again). */
export function ContactStatusButton({ id, status, label, errors }: { id: string; status: Status; label: string; errors: ErrorTexts }) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(errors);

  async function run() {
    if ((await submit(`/api/v1/admin/messages/${id}/status`, { status }, "PUT")).ok) router.refresh();
  }

  return (
    <div className="flex flex-col gap-1">
      <Button variant="secondary" size="sm" onClick={run} disabled={busy} aria-busy={busy}>
        {label}
      </Button>
      {formError && (
        <p role="alert" className="text-sm text-red-600 dark:text-red-400">
          {formError}
        </p>
      )}
    </div>
  );
}

/** Deletes a newsletter address for good, after a confirmation. */
export function SubscriberDeleteButton({ id, label, confirmText, errors }: { id: string; label: string; confirmText: string; errors: ErrorTexts }) {
  const router = useRouter();
  const { busy, submit, formError } = useApiForm(errors);

  async function run() {
    if (!window.confirm(confirmText)) return;
    if ((await submit(`/api/v1/admin/newsletter/${id}`, undefined, "DELETE")).ok) router.refresh();
  }

  return (
    <>
      <Button variant="ghost" size="sm" onClick={run} disabled={busy} aria-busy={busy}>
        {label}
      </Button>
      {formError && (
        <span role="alert" className="text-sm text-red-600 dark:text-red-400">
          {formError}
        </span>
      )}
    </>
  );
}
