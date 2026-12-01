using System;
using UnityEngine;

// Approximate, offline ephemerides in equatorial coordinates of date.
// Solar: USNO approximate solar coordinates. Lunar: Schlyter low-precision elements.
// No satellite prediction: the client recording remains authoritative.
public static class EOSATAstronomy
{
    public const double AUkm = 149597870.7;
    const double Rad = Math.PI / 180.0;
    static double Sin(double d) => Math.Sin(d * Rad);
    static double Cos(double d) => Math.Cos(d * Rad);
    static double Wrap(double d) => (d % 360.0 + 360.0) % 360.0;
    static double Days(DateTime utc) => (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays;
    public static float Gmst(DateTime utc)
    {
        double n = Days(utc), t = n / 36525.0;
        return (float)Wrap(280.46061837 + 360.98564736629*n + .000387933*t*t - t*t*t/38710000.0);
    }
    // All vectors in this class use conventional ECI ordering (X,Y,Z north).
    public static Vector3 ToUnity(Vector3 v) => new Vector3(v.x, v.z, v.y);
    public static Vector3 SunKm(DateTime utc)
    {
        double n = Days(utc), g = Wrap(357.528 + .9856003*n);
        double l = Wrap(280.460 + .9856474*n + 1.915*Sin(g) + .020*Sin(2*g));
        double eps = 23.439 - .0000004*n;
        double r = AUkm*(1.00014 - .01671*Cos(g) - .00014*Cos(2*g));
        return new Vector3((float)(r*Cos(l)), (float)(r*Sin(l)*Cos(eps)), (float)(r*Sin(l)*Sin(eps)));
    }
    public static Vector3 MoonKm(DateTime utc)
    {
        double d = Days(utc) + 1.5;
        double node = Wrap(125.1228 - .0529538083*d), w = Wrap(318.0634 + .1643573223*d);
        double m = Wrap(115.3654 + 13.0649929509*d), e = .0549, a = 60.2666;
        double E = m*Rad;
        for (int j=0; j<6; j++) E -= (E-e*Math.Sin(E)-m*Rad)/(1-e*Math.Cos(E));
        double x = a*(Math.Cos(E)-e), y = a*Math.Sqrt(1-e*e)*Math.Sin(E);
        double v = Math.Atan2(y,x)/Rad, r = Math.Sqrt(x*x+y*y), u = v+w;
        double xe = r*(Cos(node)*Cos(u)-Sin(node)*Sin(u)*Cos(5.1454));
        double ye = r*(Sin(node)*Cos(u)+Cos(node)*Sin(u)*Cos(5.1454));
        double ze = r*Sin(u)*Sin(5.1454);
        double lon = Math.Atan2(ye,xe)/Rad, lat = Math.Atan2(ze,Math.Sqrt(xe*xe+ye*ye))/Rad;
        double ms = Wrap(356.0470 + .9856002585*d), ls = ms + 282.9404 + .0000470935*d;
        double D = m+w+node-ls, F = m+w;
        // Dominant lunar perturbations (lower-precision subset).
        lon += -1.274*Sin(m-2*D)+.658*Sin(2*D)-.186*Sin(ms)-.059*Sin(2*m-2*D)-.057*Sin(m-2*D+ms)+.053*Sin(m+2*D);
        lat += -.173*Sin(F-2*D)-.055*Sin(m-F-2*D)-.046*Sin(m+F-2*D);
        r += -.58*Cos(m-2*D)-.46*Cos(2*D);
        r *= 6378.137;
        xe = r*Cos(lon)*Cos(lat); ye = r*Sin(lon)*Cos(lat); ze = r*Sin(lat);
        double eps = 23.4393 - 3.563e-7*d;
        return new Vector3((float)xe,(float)(ye*Cos(eps)-ze*Sin(eps)),(float)(ye*Sin(eps)+ze*Cos(eps)));
    }
}
