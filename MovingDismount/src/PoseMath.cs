using System;

namespace MovingDismount;

/// <summary>Vector in the rider's model space: x = right, y = forward, z = up.</summary>
internal readonly struct V3
{
    public readonly float X, Y, Z;

    public V3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static readonly V3 Right = new(1f, 0f, 0f);
    public static readonly V3 Forward = new(0f, 1f, 0f);
    public static readonly V3 Up = new(0f, 0f, 1f);

    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);

    public static float Dot(V3 a, V3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static V3 Cross(V3 a, V3 b) => new(
        (a.Y * b.Z) - (a.Z * b.Y),
        (a.Z * b.X) - (a.X * b.Z),
        (a.X * b.Y) - (a.Y * b.X));

    public float Length => (float)Math.Sqrt(Dot(this, this));

    public V3 Normalized()
    {
        float length = Length;
        return length > 1e-6f ? this * (1f / length) : Up;
    }
}

/// <summary>Unit quaternion. a * b applies b first, then a.</summary>
internal readonly struct Quat
{
    public readonly float W, X, Y, Z;

    public Quat(float w, float x, float y, float z)
    {
        W = w;
        X = x;
        Y = y;
        Z = z;
    }

    public static readonly Quat Identity = new(1f, 0f, 0f, 0f);

    public Quat Inverse => new(W, -X, -Y, -Z);

    public static Quat operator *(Quat a, Quat b) => new(
        (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z),
        (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
        (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W));

    public V3 Rotate(V3 v)
    {
        V3 q = new(X, Y, Z);
        V3 t = V3.Cross(q, v) * 2f;
        return v + (t * W) + V3.Cross(q, t);
    }

    public static Quat FromAxis(V3 axis, float degrees)
    {
        double half = degrees * Math.PI / 360.0;
        float s = (float)Math.Sin(half);
        V3 n = axis.Normalized();
        return new Quat((float)Math.Cos(half), n.X * s, n.Y * s, n.Z * s);
    }

    /// <summary>Shortest rotation that turns one direction into another.</summary>
    public static Quat Arc(V3 from, V3 to)
    {
        V3 a = from.Normalized();
        V3 b = to.Normalized();
        float dot = V3.Dot(a, b);
        if (dot < -0.9999f)
        {
            return FromAxis(V3.Right, 180f);
        }

        V3 c = V3.Cross(a, b);
        return new Quat(1f + dot, c.X, c.Y, c.Z).Normalized();
    }

    /// <summary>Rotation whose columns are the three given axes (each is normalized first).</summary>
    public static Quat FromAxes(V3 s, V3 f, V3 u)
    {
        s = s.Normalized();
        f = f.Normalized();
        u = u.Normalized();
        float trace = s.X + f.Y + u.Z;
        Quat q;
        if (trace > 0f)
        {
            float r = (float)Math.Sqrt(1f + trace) * 2f;
            q = new Quat(0.25f * r, (f.Z - u.Y) / r, (u.X - s.Z) / r, (s.Y - f.X) / r);
        }
        else if (s.X > f.Y && s.X > u.Z)
        {
            float r = (float)Math.Sqrt(1f + s.X - f.Y - u.Z) * 2f;
            q = new Quat((f.Z - u.Y) / r, 0.25f * r, (f.X + s.Y) / r, (u.X + s.Z) / r);
        }
        else if (f.Y > u.Z)
        {
            float r = (float)Math.Sqrt(1f + f.Y - s.X - u.Z) * 2f;
            q = new Quat((u.X - s.Z) / r, (f.X + s.Y) / r, 0.25f * r, (u.Y + f.Z) / r);
        }
        else
        {
            float r = (float)Math.Sqrt(1f + u.Z - s.X - f.Y) * 2f;
            q = new Quat((s.Y - f.X) / r, (u.X + s.Z) / r, (u.Y + f.Z) / r, 0.25f * r);
        }

        return q.Normalized();
    }

    public static Quat Slerp(Quat a, Quat b, float t)
    {
        float dot = (a.W * b.W) + (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
        float sign = dot < 0f ? -1f : 1f;
        dot = Math.Min(1f, dot * sign);
        float wa = 1f - t;
        float wb = t;
        if (dot < 0.9995f)
        {
            double angle = Math.Acos(dot);
            double sin = Math.Sin(angle);
            wa = (float)(Math.Sin((1f - t) * angle) / sin);
            wb = (float)(Math.Sin(t * angle) / sin);
        }

        wb *= sign;
        return new Quat(
            (a.W * wa) + (b.W * wb),
            (a.X * wa) + (b.X * wb),
            (a.Y * wa) + (b.Y * wb),
            (a.Z * wa) + (b.Z * wb)).Normalized();
    }

    public Quat Normalized()
    {
        float length = (float)Math.Sqrt((W * W) + (X * X) + (Y * Y) + (Z * Z));
        return length > 1e-6f ? new Quat(W / length, X / length, Y / length, Z / length) : Identity;
    }
}
