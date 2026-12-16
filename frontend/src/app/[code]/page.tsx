import { notFound, redirect } from "next/navigation";
import { cleanCode, isCode } from "@/lib/code";

/**
 * Short join link: jmsgameguides.net/ABC234 (or /abc-234) takes a student straight into that game.
 * Every real page has its own folder, and those win over this one. Codes never contain O or I, so a
 * page name like /logout or /invite can't be mistaken for a code. Anything that isn't a code is a 404.
 * Nothing is looked up here: the play page joins through the hub, which keeps the wrong-guess limits.
 */
export default async function ShortJoin({ params }: { params: Promise<{ code: string }> }) {
  const { code } = await params;
  const typed = decodeURIComponent(code);
  if (!isCode(typed)) notFound();
  redirect(`/play/${cleanCode(typed)}`);
}
