export function runSettings(form: HTMLFormElement, live: boolean) {
  const data = new FormData(form)
  const yes = (name: string) => data.has(name)
  const timer = (name: string) =>
    data.get(name) ? Number(data.get(name)) : undefined
  const shuffle = (name: string) =>
    data.get(name) ? data.get(name) === 'yes' : undefined
  const overrides = {
    seconds: timer('seconds'),
    totalSeconds: timer('totalSeconds'),
    shuffleQuestions: shuffle('shuffleQuestions'),
    shuffleAnswers: shuffle('shuffleAnswers'),
  }
  const close = String(data.get('closesAt') ?? '')
  return {
    rules: {
      allowGuests: yes('guests'),
      limit: yes('unlimited') ? null : Number(data.get('limit') ?? 1),
      free: yes('free'),
      game: yes('game'),
      reveal: String(data.get('reveal')),
      showCounts: yes('counts'),
      showPlace: yes('place'),
      showBoard: yes('board'),
      showStatistics: yes('statistics'),
      allowFinish: yes('allowFinish'),
      graceMinutes: Number(data.get('grace') ?? 60),
      overrides: Object.values(overrides).some((v) => v !== undefined)
        ? overrides
        : undefined,
    },
    closesAt: close ? new Date(close).toISOString() : undefined,
    live: live
      ? {
          individual: yes('individual'),
          lateJoin: yes('lateJoin'),
          topFive: yes('topFive'),
        }
      : undefined,
  }
}
