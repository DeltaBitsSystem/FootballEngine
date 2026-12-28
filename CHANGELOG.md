# Changelog

All notable changes to FootballEngine. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

First public snapshot after months of private development.

### Added

* Deterministic match engine: 22 players that perceive, decide and move at 40 Hz, with ball flight, spin and bounce.
* 3D match viewer on WebGPU with broadcast, tactical, behind goal, touchline and close up cameras.
* Career mode: calendar, squad, tactics, training, scouting, transfers, finances, board, news and inbox.
* Rival managers with personalities who study your team before facing you.
* Key-moment pacing that stops the match for chances and manager signals.
* Match replays: watch any played match again and jump to any moment through a timeline of goals, saves, set pieces, cards and substitutions.
* Mod editor with countries, leagues, cups, clubs, kits and squads, plus publishing and a library.
* Calibration CLI (`Training`) that validates results on held-out matches.
* English and Spanish interface.
* Your manager has a character: abilities that grow from what you did, a name you earn or lose, a standing in each country, and goals your career sets you. The "Your career" page explains each one.
* Every club has its own stadium, drawn from architectural rules, in a town of its own. The board can extend or roof a stand, close the corners or move to a new ground.
* Winning a title moves the board and the fans. Before, only the points of the last match did.
* A club signing free moves in the spring counts the wages it has already promised. Before, each one was measured against the same money.
* Every screen shows the June a player's contract really ends. They showed the year before.
* The manager's contract ends. The board offers another in the last spring if it trusts him; otherwise he leaves in July and looks for a job.
* A national coach has a year of work: monthly reports, clubs that ask him to spare a tired star, players who want their place back and youngsters the country asks for.
* Rival managers answer what they see during a match: a tired or beaten defender, a line that moved up, a block that dropped. Each answer is an event.
* Orders on single opponents and routines for corners and free kicks, before and during the match.
* Players choose with what they remember of the pitch, not with exact positions. A pass played through a man they had misplaced is recorded as a misreading.
* Clubs appear as knitted scarves in the pattern of their shirt, in the sidebar, before and after a match, and on the front page. What needs an answer shows its last day on a calendar leaf.

### Changed

* A match now simulates in 2.8 s on one core, down from 5.0 s.
* Advancing the calendar is about twice as fast, and the game saves once per stop instead of once per day.
* Careers created by earlier builds, and the old preferences file, are not read. The files are left where they are.
* Players tire more, during a match and across weeks, and morale moves how well they think.
* Scouting shows what your staff know about a player, not his exact numbers.
* Every page fills the window, and the interface size can be changed in the settings.
* Turf, players, goals and nets in the match viewer are built from finer materials, and the picture is sharp at every interface size.
* The result of your match comes with its consequences: board, supporters and dressing room.

### Fixed

* Starting a new career no longer overwrites the previous one.
* The game waits for the last save before closing.
* Careers are always kept in the user's data folder, never in the folder the game was launched from.
