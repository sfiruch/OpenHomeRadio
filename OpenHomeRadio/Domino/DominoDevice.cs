namespace OpenHomeRadio.Domino;

/// <summary>
/// Identifies one controllable Domino channel: the 24-bit button address an actuator has learned. Read it from a
/// received frame of the remote button you want to emulate.
/// </summary>
/// <param name="Address">24-bit button address (frame bytes 5–7). Every remote button has its own address.</param>
public readonly record struct DominoDevice(uint Address);
