import { BRAND } from "@/lib/brand";

export const metadata = { title: `Terms of use · ${BRAND.name}` };

export default function TermsPage() {
  return (
    <article className="card stack" style={{ maxWidth: 760, margin: "20px auto" }}>
      <h1>{BRAND.name} terms of use</h1>
      <p className="muted">By signing in you agree to these terms.</p>
      <ol className="stack" style={{ paddingLeft: 20 }}>
        <li><b>A free gift.</b> {BRAND.name} is built by Colin Bird and given to the school free of charge. Nobody pays for it, and there is no contract or service level.</li>
        <li><b>Support can stop.</b> Colin may change, pause, or stop running {BRAND.name} at any time and for any reason. He will try to give the school notice and a chance to export its boards, but is not required to.</li>
        <li><b>As is.</b> {BRAND.name} is provided &quot;as is&quot;, without warranty of any kind. It may have bugs, be offline, or lose data. Don&apos;t rely on it for grading or as the only copy of your questions.</li>
        <li><b>Limited liability.</b> To the extent the law allows, Colin is not liable for any loss or damage arising from use of {BRAND.name}.</li>
        <li><b>For school use.</b> Teacher accounts are by invitation from the site admin and may be turned off at any time. Students play without accounts. Use the site for school purposes only.</li>
        <li><b>Be respectful.</b> Don&apos;t try to break, overload, or get around the site&apos;s protections, or use content that breaks school rules.</li>
        <li><b>Your content.</b> Teachers keep ownership of the boards and questions they create. By adding content you allow the site to store it and show it to the people it is shared with.</li>
        <li><b>Data.</b> For teachers, the site stores a display name, username, a scrambled (hashed) password, and the boards they make. Students never give a name: each one gets a random nickname that lives only in the running game. Like any website, the server keeps a short-lived technical log of visits (network address, time, page and browser type), used only to keep the site secure and working and deleted after 14 days. Nothing is sold, shared, or used for advertising. The school may ask for its data to be deleted.</li>
        <li><b>Not affiliated.</b> {BRAND.name} is not connected with or endorsed by any television game show or its owners.</li>
        <li><b>Changes.</b> These terms may be updated. Continuing to use the site means accepting the current version.</li>
      </ol>
    </article>
  );
}
