import Link from "next/link";
import { BRAND } from "@/lib/brand";
import { RELEASES } from "@/lib/releaseNotes";

export const metadata = { title: `About · ${BRAND.name}` };

const SOURCE_URL = "https://github.com/See-Bee9/study-grid";

export default function AboutPage() {
  return (
    <article className="card stack" style={{ maxWidth: 760, margin: "20px auto" }}>
      <h1>About {BRAND.name}</h1>
      <p>
        {BRAND.name} is a free review game for the classroom. A teacher builds a board of questions,
        puts it up on the projector, and students join from their own laptops with a game code to
        pick a square, recall the answer, and buzz in.
      </p>
      <p>
        Students never make an account or give their name. Each one gets a random nickname that lasts
        only for the game. Teachers get an account by invitation from the site admin.
      </p>
      <p>
        {BRAND.name} is a gift to the school, built and run by Colin Bird. It is not
        affiliated with any TV game show. See the <Link href="/terms">terms of use</Link> for the details.
      </p>
      <p>
        {BRAND.name} is open source under the{" "}
        <a href="https://www.gnu.org/licenses/agpl-3.0.html">GNU Affero General Public License</a>{" "}
        (version 3 or later). Anyone can read, copy and change the{" "}
        <a href={SOURCE_URL}>source code</a>, as long as they share their changes the same way.
      </p>

      <section className="stack" id="release-notes">
        <h2>Release notes</h2>
        {RELEASES.map((r) => (
          <div key={r.date} className="stack" style={{ gap: 6 }}>
            <h3 style={{ margin: 0 }}>
              {r.title} <span className="muted" style={{ fontWeight: 400, fontSize: ".9rem" }}>· {r.date}</span>
            </h3>
            <ul style={{ paddingLeft: 20, margin: 0 }}>
              {r.changes.map((c) => <li key={c}>{c}</li>)}
            </ul>
          </div>
        ))}
      </section>
    </article>
  );
}
