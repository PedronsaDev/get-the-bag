namespace Project.AI.Alarm
{
public enum AlarmState : byte
{
    Stealth,
    Alarmed
}

public enum AlarmReason : byte
{
    GuardAlerted = 0,
    BodyFound = 1,
    CivilianCall = 2,
    CivilianKilled = 3,
    CivilianEscaped = 4
}
}
