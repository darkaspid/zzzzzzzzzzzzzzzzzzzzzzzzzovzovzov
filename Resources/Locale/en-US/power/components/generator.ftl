# SPDX-FileCopyrightText: 2023 Nemanja <98561806+EmoGarbage404@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <39013340+deltanedas@users.noreply.github.com>
# SPDX-FileCopyrightText: 2023 deltanedas <@deltanedas:kde.org>
# SPDX-FileCopyrightText: 2024 Pieter-Jan Briers <pieterjan.briers+git@gmail.com>
# SPDX-FileCopyrightText: 2024 lzk <124214523+lzk228@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

generator-clogged = {CAPITALIZE(THE($generator))} shuts off abruptly!

portable-generator-verb-start = Start generator
portable-generator-verb-start-msg-unreliable = Start the generator. This may take a few tries.
portable-generator-verb-start-msg-reliable = Start the generator.
portable-generator-verb-start-msg-unanchored = The generator must be anchored first!
portable-generator-verb-stop = Stop generator
portable-generator-start-fail = You tug the cord, but it didn't start.
portable-generator-start-success = You tug the cord, and it whirrs to life.

portable-generator-ui-title = Portable Generator
portable-generator-ui-status-stopped = Stopped:
portable-generator-ui-status-starting = Starting:
portable-generator-ui-status-running = Running:
portable-generator-ui-start = Start
portable-generator-ui-stop = Stop
portable-generator-ui-target-power-label = Target Power (kW):
portable-generator-ui-efficiency-label = Efficiency:
portable-generator-ui-fuel-use-label = Fuel use:
portable-generator-ui-fuel-left-label = Fuel left:
portable-generator-ui-clogged = Contaminants detected in fuel tank!
portable-generator-ui-eject = Eject
portable-generator-ui-eta = (~{ $minutes } min)
portable-generator-ui-unanchored = Unanchored
portable-generator-ui-current-output = Current output: {$voltage}
portable-generator-ui-network-stats = Network:
portable-generator-ui-network-stats-value = { POWERWATTS($supply) } / { POWERWATTS($load) }
portable-generator-ui-network-stats-not-connected = Not connected

power-switchable-generator-examine = The power output is set to {$voltage}.
power-switchable-generator-switched = Switched output to {$voltage}!

power-switchable-voltage = { $voltage ->
    [HV] [color=orange]HV[/color]
    [MV] [color=yellow]MV[/color]
    *[LV] [color=green]LV[/color]
}
power-switchable-switch-voltage = Switch to {$voltage}

fuel-generator-verb-disable-on = Turn the generator off first!

generator-panel-start = PULL START
generator-panel-stop = STOP
generator-panel-eject = Eject
generator-panel-clean = Shake grate
generator-panel-setpoint = SETPOINT
generator-panel-hours = HOURS
generator-panel-voltage = VOLTAGE
generator-panel-load = LOAD
generator-panel-frequency = FREQUENCY
generator-panel-engine = ENGINE
generator-panel-gas-temp = GASIFIER
generator-panel-run = RUN
generator-panel-anchor = ANCHOR
generator-panel-starter = START
generator-panel-fuel = FUEL
generator-panel-overload = OVERLOAD
generator-panel-fault = FAULT
generator-panel-fuel-tank = Fuel
generator-panel-wood = Planks
generator-panel-rice = Rice
generator-panel-ash = Ash
generator-panel-ash-full = ASH PAN FULL — SHAKE THE GRATE!
rice-generator-hopper-full = The rice hopper is full.
rice-generator-rice-added = You pour the rice into the hopper.
rice-generator-verb-clean = Shake the grate
rice-generator-cleaned = You clean out the ash pan.
generator-panel-key-off = OFF
generator-panel-emergency = EMERG.
generator-panel-reserve = RESERVE
generator-panel-ignition = IGNITION
generator-panel-key-run = RUN
generator-panel-key-start = START
generator-panel-output = OUTPUT
generator-panel-section-meters = METERING
generator-panel-section-controller = CONTROLLER
generator-panel-section-signals = ANNUNCIATOR
generator-panel-section-control = CONTROL
generator-panel-efficiency = Eff.
generator-panel-network = Grid
generator-panel-rating = Rated
