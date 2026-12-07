// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.20 Test Lab: switch single force components off to feel each one alone. A mask can only REMOVE forces,
// never add or amplify one. All true = no effect (the engine skips it entirely).
using System.Text;

namespace FS25RealFFB
{
    internal sealed class FfbLabMask
    {
        public bool Centering = true;   // spring
        public bool Weight = true;      // damper + friction
        public bool Bumps = true;       // Classic suspension bumps and collisions (constant force)
        public bool Terrain = true;     // Advanced kingpin torque from the ground
        public bool Texture = true;     // texture sine
        public bool Engine = true;      // engine sine

        public bool IsDefault { get { return Centering && Weight && Bumps && Terrain && Texture && Engine; } }

        public FfbLabMask Clone() { return (FfbLabMask)MemberwiseClone(); }

        // Applied to the physics request before the mixer. The terrain part is removed in the engine itself.
        public void Apply(ForceRequest o)
        {
            if (!Centering) { o.SpringNm = 0; o.SpringK = 0; o.GameSpringNm = 0; }
            if (!Weight) { o.DamperNm = 0; o.DamperK = 0; o.FrictionNm = 0; }
            if (!Texture) o.TextureNm = 0;
            if (!Engine) o.EngineNm = 0;
        }

        // Bumps live in the same constant force as the terrain: removed with the Classic part only.
        public double BumpsPart(double classicBumpNm) { return Bumps ? 0 : classicBumpNm; }

        public string Describe()
        {
            if (IsDefault) return "all forces";
            StringBuilder b = new StringBuilder("off:");
            if (!Centering) b.Append(" centering");
            if (!Weight) b.Append(" weight");
            if (!Bumps) b.Append(" bumps");
            if (!Terrain) b.Append(" terrain");
            if (!Texture) b.Append(" texture");
            if (!Engine) b.Append(" engine");
            return b.ToString();
        }
    }
}
