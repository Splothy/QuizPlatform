export default function Avatar({
  value,
  size = 40,
}: {
  value: number
  size?: number
}) {
  return (
    <svg
      className="avatar"
      width={size}
      height={size}
      aria-hidden="true"
      viewBox="0 0 100 100"
      fill="#151524"
      stroke="#151524"
      strokeWidth="4"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      {value === 1 ? (
        <path
          fill="#ff785d"
          d="M50 3 61 18 79 11 80 31 97 38 86 54 94 72 74 74 67 94 50 84 33 94 26 74 6 72 14 54 3 38 20 31 21 11 39 18Z"
        />
      ) : value === 2 ? (
        <rect x="7" y="7" width="86" height="86" rx="25" fill="#b6a4ff" />
      ) : value === 3 ? (
        <path
          fill="#78e3b6"
          d="M6 52V15Q6 5 16 10L34 20Q50 14 66 20L84 10Q94 5 94 15V52C94 108 6 108 6 52Z"
        />
      ) : (
        <circle cx="50" cy="50" r="46" fill="#ffda34" />
      )}
      <g transform={value === 0 ? 'rotate(-10 50 50)' : undefined}>
        <ellipse cx="38" cy="41" rx="4" ry="10" />
        {value === 1 ? (
          <path d="M58 45l10-6-10-5" strokeWidth="6" fill="none" />
        ) : (
          <ellipse cx="62" cy="41" rx="4" ry="10" />
        )}
        {value === 3 ? (
          <path
            d="M34 62Q44 74 50 61Q56 74 66 62"
            fill="none"
            strokeWidth="5"
          />
        ) : value === 2 ? (
          <path d="M38 63Q50 74 62 63" fill="none" strokeWidth="5" />
        ) : (
          <path d="M28 60Q50 68 72 60C66 84 34 84 28 60Z" />
        )}
      </g>
    </svg>
  )
}
