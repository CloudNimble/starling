// SPDX-License-Identifier: Apache-2.0
namespace Starling.Css.Geometry;

/// <summary>
/// What a geometry object reflects, such as the matrix of an
/// <c>SVGTransform</c> or a point of an <c>SVGPointList</c>. Each change
/// through the object's API checks <see cref="CheckWritable"/> first and
/// calls <see cref="Changed"/> after.
/// </summary>
internal abstract class GeometryReflection
{
    /// <summary>Throws NoModificationAllowedError for a read-only reflection.</summary>
    internal abstract void CheckWritable();

    internal abstract void Changed();
}
