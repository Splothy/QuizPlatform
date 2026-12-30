// Deploy only a scheduled handler. The secret and API origin belong in Worker settings.
export default {
  async scheduled(_event, env) {
    const origin = new URL(env.API_ORIGIN);
    if (origin.protocol !== "https:" || !env.CLEANUP_SECRET) {
      throw new Error("Set API_ORIGIN and CLEANUP_SECRET");
    }
    const result = await fetch(new URL("/api/internal/cleanup", origin), {
      method: "POST",
      headers: { "X-Cleanup-Secret": env.CLEANUP_SECRET },
      redirect: "error",
    });
    if (result.status !== 202 && result.status !== 409) {
      throw new Error(`Cleanup trigger failed (HTTP ${result.status})`);
    }
  },
};
