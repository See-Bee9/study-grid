import { redirect } from "next/navigation";
import { API_URL, getApiToken, getUser } from "@/lib/session";
import ApproveForm, { type OAuthParams } from "./ApproveForm";

export const dynamic = "force-dynamic";

const KEYS = ["response_type", "client_id", "redirect_uri", "code_challenge", "code_challenge_method", "state", "scope", "resource"] as const;

/**
 * OAuth approve page for AI assistants (MCP clients such as Claude) connecting to a teacher's account.
 * Signed-out teachers are sent to the login page first and come back here.
 */
export default async function AuthorizePage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const sp = await searchParams;
  const params = {} as OAuthParams;
  const qs = new URLSearchParams();
  for (const k of KEYS) {
    const v = sp[k];
    const s = Array.isArray(v) ? v[0] : v;
    if (s !== undefined) { params[k] = s; qs.set(k, s); }
  }

  if (!(await getApiToken())) redirect(`/login?next=${encodeURIComponent(`/oauth/authorize?${qs}`)}`);

  const res = await fetch(`${API_URL}/api/oauth/authorize?${qs}`, { cache: "no-store" });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) {
    if (data.redirect) redirect(data.redirect);
    return (
      <div className="card narrow stack">
        <div className="eyebrow">Connect an app</div>
        <h2 style={{ margin: 0 }}>Can&apos;t connect</h2>
        <p className="error" style={{ margin: 0 }}>{data.error ?? "Something went wrong. Try connecting again from the app."}</p>
      </div>
    );
  }

  const user = await getUser();
  return <ApproveForm params={params} clientName={data.clientName} redirectHost={data.redirectHost} loopback={data.loopback} userName={user?.name ?? ""} />;
}
