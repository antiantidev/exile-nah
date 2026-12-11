// Reset only patch choices for one game; preserve its file path and unrelated preferences.
export function resetGameSettings(games, game) {
  return { ...games, [game]: { ...(games[game] || {}), selected: [], settings: {} } };
}
