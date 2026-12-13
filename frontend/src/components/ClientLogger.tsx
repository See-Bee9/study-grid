"use client";

import { useEffect } from "react";
import { installClientLogging } from "@/lib/clientLog";

/** Mounted once in the root layout; renders nothing. */
export default function ClientLogger() {
  useEffect(() => { installClientLogging(); }, []);
  return null;
}
