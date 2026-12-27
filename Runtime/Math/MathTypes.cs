using System;
using UnityEngine;
using Unity.Mathematics.FixedPoint;
namespace SepM.Math{
    [System.Serializable]
    public struct fpq : IEquatable<fpq> {
        public fp x;
        public fp y;
        public fp z;
        public fp w;
        public fpq(fp x, fp y, fp z, fp w){
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }
        public static fpq identity = new fpq(0,0,0,1);
        public static implicit operator Quaternion(fpq q)  { return new Quaternion((float)q.x, (float)q.y, (float)q.z, (float)q.w); }
        public static implicit operator fpq(Quaternion q)  { return new fpq((fp)q.x, (fp)q.y, (fp)q.z, (fp)q.w); }
        // No == operator: it would silently replace Quaternion's approximate one, reached through the implicit cast
        public bool Equals(fpq other) => x == other.x && y == other.y && z == other.z && w == other.w;
        public override bool Equals(object obj) => obj is fpq other && Equals(other);
        public override int GetHashCode() {
            int hashCode = 1858597544;
            hashCode = hashCode * -1521134295 + x.GetHashCode();
            hashCode = hashCode * -1521134295 + y.GetHashCode();
            hashCode = hashCode * -1521134295 + z.GetHashCode();
            hashCode = hashCode * -1521134295 + w.GetHashCode();
            return hashCode;
        }
        public override string ToString(){
            return string.Format("fpq({0}, {1}, {2}, {3})", w, x, y, z);
        }
    }
}