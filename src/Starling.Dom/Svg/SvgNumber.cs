// SPDX-License-Identifier: Apache-2.0
namespace Starling.Dom.Svg;

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGNumber">SVG 2 §4.5.1</see>
/// <c>SVGNumber</c>: a detached number, or an item of a reflected number list.
/// </summary>
public sealed class SvgNumber
{
    private float _value;
    private SvgValueOwner? _owner;
    private bool _readOnly;

    /// <summary>A detached number whose value is 0.</summary>
    public SvgNumber()
    {
    }

    internal SvgNumber(float value, SvgValueOwner owner, bool readOnly)
    {
        _value = value;
        Attach(owner, readOnly);
    }

    internal bool IsDetached => _owner is null;

    internal float Current
    {
        get => _value;
        set => _value = value;
    }

    public float Value
    {
        get => _value;
        set
        {
            if (_readOnly)
            {
                throw DomException.Create("NoModificationAllowedError", "The number is read only.");
            }

            _value = value;
            _owner?.Reserialize();
        }
    }

    internal void Attach(SvgValueOwner owner, bool readOnly)
    {
        _owner = owner;
        _readOnly = readOnly;
    }

    internal void Detach()
    {
        _owner = null;
        _readOnly = false;
    }

    internal SvgNumber Copy() => new() { _value = _value };
}

/// <summary>
/// <see href="https://svgwg.org/svg2-draft/types.html#InterfaceSVGAngle">SVG 2 §4.5.3</see>
/// <c>SVGAngle</c>: a detached angle, or the angle of a marker's orient attribute.
/// </summary>
public sealed class SvgAngle
{
    private SvgAngleValue _value;
    private SvgValueOwner? _owner;
    private bool _readOnly;

    /// <summary>A detached angle whose value is the unitless number 0.</summary>
    public SvgAngle() => _value = SvgAngleValue.Zero;

    internal SvgAngle(SvgValueOwner owner, bool readOnly)
    {
        _value = SvgAngleValue.Zero;
        _owner = owner;
        _readOnly = readOnly;
    }

    internal SvgAngleValue Current
    {
        get => _value;
        set => _value = value;
    }

    public ushort UnitType => (ushort)_value.Unit;

    /// <summary>The value in degrees.</summary>
    public float Value
    {
        get => (float)(_value.Number * SvgAngleValue.DegreesPer(_value.Unit));
        set
        {
            ThrowIfReadOnly();
            _value = new SvgAngleValue(value, SvgAngleUnit.Unspecified);
            _owner?.Reserialize();
        }
    }

    public float ValueInSpecifiedUnits
    {
        get => _value.Number;
        set
        {
            ThrowIfReadOnly();
            _value = _value with { Number = value };
            _owner?.Reserialize();
        }
    }

    public string ValueAsString
    {
        get => _value.Serialize();
        set
        {
            ThrowIfReadOnly();
            if (!SvgValueParser.TryParseAngle(value, out var parsed))
            {
                throw DomException.Create("SyntaxError", $"'{value}' is not a number or an angle.");
            }

            _value = parsed;
            _owner?.Reserialize();
        }
    }

    public void NewValueSpecifiedUnits(int unitType, float valueInSpecifiedUnits)
    {
        ThrowIfReadOnly();
        _value = new SvgAngleValue(valueInSpecifiedUnits, RequireUnit(unitType));
        _owner?.Reserialize();
    }

    public void ConvertToSpecifiedUnits(int unitType)
    {
        ThrowIfReadOnly();
        var unit = RequireUnit(unitType);
        double degrees = _value.Number * SvgAngleValue.DegreesPer(_value.Unit);
        _value = new SvgAngleValue((float)(degrees / SvgAngleValue.DegreesPer(unit)), unit);
        _owner?.Reserialize();
    }

    private static SvgAngleUnit RequireUnit(int unitType) =>
        unitType is >= (int)SvgAngleUnit.Unspecified and <= (int)SvgAngleUnit.Grad
            ? (SvgAngleUnit)unitType
            : throw DomException.Create("NotSupportedError", $"{unitType} is not an angle unit type.");

    private void ThrowIfReadOnly()
    {
        if (_readOnly)
        {
            throw DomException.Create("NoModificationAllowedError", "The angle is read only.");
        }
    }
}
