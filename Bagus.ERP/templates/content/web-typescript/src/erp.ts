import { BagusClient } from "bagus-erp";

function setting(name: string): string {
  const value = process.env[name];
  if (!value) throw new Error(`Set ${name}.`);
  return value;
}

export const erp = new BagusClient({ baseUrl: setting("BAGUS_URL"), clientId: setting("BAGUS_CLIENT_ID"), clientSecret: setting("BAGUS_CLIENT_SECRET") });
