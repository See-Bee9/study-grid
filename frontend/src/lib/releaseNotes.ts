// Release notes shown on the About page, newest first.
// Write them for teachers: what changed for them, in plain words, no code names.
export type Release = { date: string; title: string; changes: string[] };

export const RELEASES: Release[] = [
  {
    date: "December 16, 2026",
    title: "Signing back in",
    changes: [
      "If your sign-in has run out (for example a game tab left open overnight), the teacher's game screen now takes you to the sign-in page and brings you straight back to the same board, instead of showing a connection error.",
    ],
  },
  {
    date: "December 16, 2026",
    title: "Join links",
    changes: [
      "Every game has its own short join link with the code built in, like jmsgameguides.net/ABC234. Students who open it go straight into the game, with nothing to type.",
      "The link works with or without the dash, in capital or small letters.",
      "In the waiting room, the teacher's screen has a Copy invite to clipboard button. Paste the invite into your class page or chat before you start the game.",
    ],
  },
  {
    date: "December 16, 2026",
    title: "Every laptop plays for itself",
    changes: [
      "No more teams. Each laptop is its own player, with its own buzzer and score, under its random nickname. Groups of students can share a laptop.",
      "The teacher's screen shows a score card for every laptop and a Top 10 box. The board window shows the nickname of whoever buzzed first, and the top 10 at the end.",
      "Students see only their own score and their place in line. Their laptops no longer receive anyone else's nickname or score.",
      "If a student's laptop drops off the Wi-Fi for a moment, it catches up to the game on its own when it reconnects.",
      "Fixed a problem where a student (or the teacher's screen) could be dropped when the whole class joined at the same moment.",
      "Tested on the real server with far more students than a school day needs. The site is rated for 10 classrooms playing at once.",
    ],
  },
  {
    date: "December 15, 2026",
    title: "Eagle Quest, the board window, and teams",
    changes: [
      "The app has a new name: Eagle Quest.",
      "Board window: open the game board in its own window for the classroom projector. Before the game it shows the join address in big letters, during the game it shows the board and clues, and at the end it shows the scores. Answers stay on the teacher's screen only.",
      "Waiting room: students join first, then the teacher presses Start game and the class is dealt into teams. Late arrivals go onto the smallest team.",
      "Each team has its own color, and a standings box keeps the scores in view.",
      "Students join as soon as they type the game code. There is no second Join button to press.",
      "Teachers see only their own boards. To copy a board to another teacher, ask your AI assistant to export it.",
      "Solo study is turned off for now. Visitors who aren't signed in can only join a game.",
      "Cleaner layout for the host screen, the board editor and the game boards page, with clearer buttons.",
      "Removed a few nicknames that students could turn into jokes or that are also real first names.",
      "Security fixes from a full review, including shorter-lived sign-in tokens for live games and keeping invite links out of the server logs.",
      "Eagle Quest is now open source under the GNU AGPL license.",
    ],
  },
  {
    date: "December 14, 2026",
    title: "Student privacy and teacher invites",
    changes: [
      "Students no longer give their names. Each student gets a random two-word nickname, like \"Swift Otter\", that lasts only for that game.",
      "Game codes are now 6 characters (shown like ABC-234), and the site slows down anyone who keeps guessing wrong codes.",
      "Teachers join by an invite link from the site admin and pick their own username and password. No school email sign-in is needed.",
      "Teachers can connect an AI assistant to their account to build and run boards for them.",
      "A fresh look in school blue and gold.",
      "Visit logs are trimmed to the basics and deleted after 14 days.",
    ],
  },
  {
    date: "December 13, 2026",
    title: "First version",
    changes: [
      "Teachers build question boards by category and point value.",
      "Run a live class game: students join from their own laptops with a game code and buzz in, and the teacher marks answers right or wrong.",
      "Terms of use page.",
      "Errors in students' and teachers' browsers are reported to the server so they can be fixed.",
    ],
  },
];
