#!/bin/sh
# Starts ab_server as a ControlLogix with the ten Line 3 tags.
# BOOL and STRING tags are DINT here: 0 or 1 for a flag, a number for the line state.
# Extra arguments are passed through, for example: --delay=10

exec ab_server --plc=ControlLogix --path=1,0 \
    --tag=Conveyor_Running:DINT[1] \
    --tag=Conveyor_Speed:REAL[1] \
    --tag=Conveyor_MotorTemperature:REAL[1] \
    --tag=Filler_BottlesFilled:DINT[1] \
    --tag=Filler_Pressure:REAL[1] \
    --tag=Filler_TankTemperature:REAL[1] \
    --tag=Capper_Torque:REAL[1] \
    --tag=Capper_Rejects:DINT[1] \
    --tag=Capper_AlarmActive:DINT[1] \
    --tag=Line_State:DINT[1] \
    "$@"
