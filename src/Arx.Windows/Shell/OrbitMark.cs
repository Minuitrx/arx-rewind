namespace Arx.Windows.Shell;

/// <summary>
/// Le signe d'ARX REWIND : un anneau ouvert que termine un point orange, tournant à rebours.
/// Les angles sont ceux de GDI+ : 0 à droite, sens horaire.
/// </summary>
internal static class OrbitMark
{
    public const float RestAngle = 225; // en haut à gauche
    private const float Gap = 62;

    /// <param name="turn">Position du point : 0 au repos, 1 après un tour complet à rebours.</param>
    /// <param name="closed">0 anneau ouvert, 1 anneau refermé.</param>
    public static void Draw(Painter painter, float centerX, float centerY, float radius, float thickness, float dotRadius,
        uint ring, uint dot, double turn = 0, double closed = 0)
    {
        double head = RestAngle - turn * 360;
        float gap = (float)(Gap * (1 - closed));
        // La traînée part juste après le point, dans le sens horaire : le chemin déjà parcouru.
        painter.Arc(ring, thickness, centerX, centerY, radius, (float)head + gap / 3, 360 - gap);
        double radians = head * Math.PI / 180;
        painter.Dot(dot, centerX + radius * (float)Math.Cos(radians), centerY + radius * (float)Math.Sin(radians), dotRadius);
    }
}
