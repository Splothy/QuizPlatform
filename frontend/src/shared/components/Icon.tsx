const paths = {
  plus: 'M5 12h14M12 5v14',
  check: 'm4 12 5 5 11-11',
  play: 'M6 4v16l13-8Z',
  search: 'M17 17l5 5M19 10.5a8.5 8.5 0 1 1-17 0 8.5 8.5 0 1 1 17 0',
  grid: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
  code: 'M7 7l-5 5 5 5m10-10 5 5-5 5M14 4l-4 16',
  globe:
    'M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M2 12h20M12 2c-6 5-6 15 0 20 6-5 6-15 0-20',
  flask: 'M8 3h8m-6 0v7L4 19q-1 2 2 2h12q3 0 2-2l-6-9V3M8 14h8',
  temple: 'M2 9l10-6 10 6H2ZM5 12v6m5-6v6m4-6v6m5-6v6M2 21h20',
  movie: 'M3 11h18v10H3zM3 11 2 6l18-4 1 5zM7 5l4 4m2-5 4 4',
  trophy:
    'M6 3h12v6a6 6 0 1 1-12 0zM6 5H2q0 7 5 7m11-7h4q0 7-5 7M12 15v6m-5 0h10',
  timer: 'M20 14a8 8 0 1 1-16 0 8 8 0 1 1 16 0M12 14l3-3M10 2h4m-2 0v3m6 3 2-2',
  cards:
    'M9 3h10q2 0 2 2v10q0 2-2 2H9q-2 0-2-2V5q0-2 2-2ZM3 8v11q0 2 2 2h11M11 8h6m-6 4h4',
  right: 'M9 6l6 6-6 6',
  back: 'M20 12H4m7-7-7 7 7 7',
  close: 'M6 6l12 12M6 18 18 6',
}

export type IconName = keyof typeof paths

export default function Icon({ name }: { name: IconName }) {
  return (
    <svg
      aria-hidden="true"
      className="icon"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.85"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <path d={paths[name]} />
    </svg>
  )
}
