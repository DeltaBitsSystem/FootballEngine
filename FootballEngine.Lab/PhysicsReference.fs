namespace FootballEngine.Lab

/// Provisional literature ranges for elite football. They are placeholders to be replaced by ranges derived from open
/// tracking data (Metrica Sports samples, SkillCorner open data); until then an OUT line is a question, not a bug.
module PhysicsReference =

    type Range =
        { Name: string
          Unit: string
          Lo: float
          Hi: float }

    let private r name unit lo hi =
        { Name = name
          Unit = unit
          Lo = lo
          Hi = hi }

    let topSpeed = r "top sprint speed" "m/s" 8.5 10.0
    // The lab reads the integrator's first step, not a GPS-smoothed peak (3 to 6 m/s2): sprint force-velocity
    // profiles of team-sport players put the horizontal push from rest at 6 to 9 N/kg.
    let peakAcceleration = r "peak acceleration" "m/s2" 6.0 9.0
    let peakDeceleration = r "peak deceleration" "m/s2" 4.0 8.0
    // Timing-gate tests of professional players, started 0.5 m behind the first gate.
    let sprint10 = r "sprint 10 m (gates)" "s" 1.6 1.9
    let sprint30 = r "sprint 30 m (gates)" "s" 3.9 4.4
    let shotSpeed = r "shot speed" "m/s" 20.0 35.0
    let groundPass30Time = r "ground pass 30 m time" "s" 1.5 2.5

    let passSpeedByDistance =
        [ r "pass speed 0-10 m (p50)" "m/s" 6.0 14.0
          r "pass speed 10-20 m (p50)" "m/s" 9.0 18.0
          r "pass speed 20-35 m (p50)" "m/s" 12.0 24.0
          r "pass speed 35+ m (p50)" "m/s" 15.0 30.0 ]

    let status (range: Range) value =
        if value < range.Lo then "LOW"
        elif value > range.Hi then "HIGH"
        else "OK"

    let line (range: Range) value =
        sprintf "  %-28s %8.2f %-4s [%.1f..%.1f] %s" range.Name value range.Unit range.Lo range.Hi (status range value)
