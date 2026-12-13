import { getUser } from "@/lib/session";
import Dashboard from "@/components/Dashboard";

export default async function Home() {
  const user = await getUser();
  return <Dashboard signedIn={!!user} />;
}
