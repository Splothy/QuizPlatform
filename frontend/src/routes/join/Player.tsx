export default function Player({ cap = false }: { cap?: boolean }) {
  return (
    <svg
      className="player-icon"
      viewBox="0 0 100 100"
      width="104"
      height="104"
      aria-hidden="true"
    >
      <g
        stroke="#151524"
        strokeWidth="3.5"
        strokeLinejoin="round"
        strokeLinecap="round"
      >
        <path d="M12 95Q16 68 50 68T88 95Z" fill="#abdaff" />
        <path d="M35 74Q50 99 65 74" fill="#fff" />
        <path
          d="M17 44Q17 14 50 14T83 44L86 58Q87 80 50 80T14 58Z"
          fill="#ffda34"
        />
        <g fill="#151524">
          <ellipse cx="38" cy="49" rx="2" ry="5" />
          <ellipse cx="65" cy="49" rx="2" ry="5" />
        </g>
        <path d="M43 61Q52 71 61 60" fill="none" />
        {cap && (
          <g fill="#ff8477">
            <path d="M14 39Q12 9 46 7T83 30Z" />
            <path d="M38 36Q82 13 95 28Q95 35 38 36Z" />
            <circle cx="43" cy="6" r="4" />
          </g>
        )}
      </g>
    </svg>
  )
}
