using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace StickerSheet {
    // A drag translates each sample in the same direction with a different
    // weight. Clip the proposed displacement, rather than moving points one
    // by one. This preserves the brush profile and the replayable edit.
    internal sealed class DragGuard {
        sealed class Mask {
            public readonly int width,height;
            public readonly byte[] alpha;
            public Mask(Bitmap image) {
                width=image.Width;height=image.Height;
                alpha=new byte[width*height];
                byte[] row=new byte[4*width];
                var data=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try {
                    for(int y=0;y<height;y++) {
                        Marshal.Copy(IntPtr.Add(data.Scan0,data.Stride*y),row,0,row.Length);
                        for(int x=0;x<width;x++)alpha[y*width+x]=row[4*x+3];
                    }
                } finally {image.UnlockBits(data);}
            }
        }
        static readonly ConditionalWeakTable<Bitmap,Mask> masks=new ConditionalWeakTable<Bitmap,Mask>();
        struct Vertex {
            public int ring,previous,next;
            public double x,y,dx,dy,arc,length;
        }
        struct Block {
            public int first,end,ring;
            public bool moving;
            public double left,top,right,bottom;
        }
        // Keep short contiguous runs of chords together. Only runs with
        // overlapping swept boxes need a point-to-chord contact query.
        const int Run=16;
        readonly Vertex[] vertices;
        readonly Block[] blocks;
        readonly double[] perimeter;
        readonly string[] colors;
        readonly string trimReason;
        readonly double gap,between,pixelsX,pixelsY,join;
        readonly double[][] links;
        readonly Mask mask;
        double limit;
        public string Reason {get;private set;}

        public DragGuard(PointF[][] paths,string[] colors,double artInches,Bitmap art,float aw,float ah,
                         double joinInches,double[][] links=null,int outerThou=25,int trimThou=25) {
            this.colors=colors;this.links=links;
            gap=trimThou==0?0:(trimThou+.1)/1000/artInches;
            trimReason=String.Format("{0:0.000} in clearance",trimThou/1000m);
            // Leave drawing room between inks even when the neighbor is
            // locked. The adjustable self-return rule still applies separately.
            between=(Math.Min(10,.4*outerThou)+.15)/1000/artInches;
            join=(joinInches+.00015)/(2*artInches);
            if(art!=null) {
                mask=masks.GetValue(art,b=>new Mask(b));
                pixelsX=mask.width/(double)aw;pixelsY=mask.height/(double)ah;
            }
            int vertexCount=0,blockCount=0;
            foreach(var path in paths) {vertexCount+=path.Length;blockCount+=(path.Length+Run-1)/Run;}
            vertices=new Vertex[vertexCount];blocks=new Block[blockCount];
            perimeter=new double[paths.Length];
            int k=0,bk=0;
            for(int r=0;r<paths.Length;r++) {
                var path=paths[r];int n=path.Length;
                for(int i=0;i<n;i++,k++) {
                    if(i%Run==0)blocks[bk++]=new Block{first=k,end=k+Math.Min(n-i,Run),ring=r};
                    PointF a=path[i],b=path[(i+1)%n];
                    double x=b.X-a.X,y=b.Y-a.Y;
                    double len=Math.Sqrt(x*x+y*y);
                    vertices[k]=new Vertex{x=a.X,y=a.Y,ring=r,arc=perimeter[r],length=len,
                        previous=i==0?k+n-1:k-1,next=i==n-1?k+1-n:k+1};
                    perimeter[r]+=len;
                }
            }
        }
        void Restrict(double t,string reason) {
            if(t>=limit)return;
            limit=Math.Max(0,t);Reason=reason;
        }
        public double Limit(PointF[][] proposed) {
            limit=1;Reason=null;
            int k=0;
            foreach(var path in proposed)foreach(var p in path) {
                vertices[k].dx=p.X-vertices[k].x;vertices[k].dy=p.Y-vertices[k].y;k++;
            }
            for(int i=0;i<vertices.Length;i++) {
                Vertex a=vertices[i],b=vertices[a.next];
                if(a.dx==0 && a.dy==0 && b.dx==0 && b.dy==0)continue;
                // A tangential pull must not turn a tiny section inside out.
                double dot=(b.x-a.x)*(b.dx-a.dx)+(b.y-a.y)*(b.dy-a.dy);
                if(a.length>1e-9 && dot*limit<-.85*a.length*a.length)
                    Restrict(-.85*a.length*a.length/dot,"curve fold");
            }
            if(limit<=0)return 0;
            for(int i=0;i<vertices.Length;i++) {
                Vertex a=vertices[i],b=vertices[a.next];
                if(a.dx==0 && a.dy==0 && b.dx==0 && b.dy==0)continue;
                if(links!=null)foreach(double[] l in links) {
                    if(l==null || l.Length<4)continue;
                    double x=l[2]-l[0],y=l[3]-l[1];
                    double f=Math.Min(1,Math.Max(0,((a.x-l[0])*x+(a.y-l[1])*y)/(x*x+y*y+1e-24)));
                    double nx=a.x-l[0]-f*x,ny=a.y-l[1]-f*y;
                    double v=-(nx*a.dx+ny*a.dy),d2=nx*nx+ny*ny;
                    // A tangent to the support capsule is a separating plane.
                    if(v>0 && d2-v*limit<join*Math.Sqrt(d2))
                        Restrict((d2-Math.Min(.99999*d2,join*Math.Sqrt(d2)))/v,"join width");
                }
                if(mask!=null)CheckInk(a,b);
                if(limit<=0)return 0;
            }
            for(int i=0;i<blocks.Length;i++)Bounds(ref blocks[i]);
            for(int i=0;i<blocks.Length;i++) {
                if(!blocks[i].moving)continue;
                for(int j=0;j<blocks.Length;j++) {
                    if(j<i && blocks[j].moving)continue;
                    double d=colors[blocks[i].ring]==colors[blocks[j].ring]?gap:between;
                    if(blocks[i].left>blocks[j].right+d || blocks[j].left>blocks[i].right+d ||
                       blocks[i].top>blocks[j].bottom+d || blocks[j].top>blocks[i].bottom+d)continue;
                    Contacts(blocks[i],blocks[j],d);
                    if(i!=j)Contacts(blocks[j],blocks[i],d);
                }
            }
            return limit;
        }
        void Bounds(ref Block block) {
            block.moving=false;
            block.left=block.top=double.MaxValue;block.right=block.bottom=double.MinValue;
            for(int i=block.first;i<=block.end;i++) {
                Vertex p=vertices[i==block.end?vertices[i-1].next:i];
                double x=p.x+p.dx*limit,y=p.y+p.dy*limit;
                if(p.dx!=0 || p.dy!=0)block.moving=true;
                block.left=Math.Min(block.left,Math.Min(x,p.x));block.top=Math.Min(block.top,Math.Min(y,p.y));
                block.right=Math.Max(block.right,Math.Max(x,p.x));block.bottom=Math.Max(block.bottom,Math.Max(y,p.y));
            }
        }
        // Sample the swept section, not just the final position. A quick
        // drag must not skip a detached detail or leap through printed ink.
        void CheckInk(Vertex a,Vertex b) {
            double sx=(b.x-a.x)*pixelsX,sy=(b.y-a.y)*pixelsY;
            double mx=(b.dx-a.dx)*pixelsX,my=(b.dy-a.dy)*pixelsY;
            double span=Math.Max(Math.Max(Math.Abs(sx),Math.Abs(sy)),
                                 Math.Max(Math.Abs(sx+limit*mx),Math.Abs(sy+limit*my)));
            int n=Math.Max(1,(int)Math.Ceiling(span*1.4));
            for(int q=0;q<n;q++) {
                double f=(double)q/n;
                double x=a.x*pixelsX+f*sx,y=a.y*pixelsY+f*sy;
                double dx=a.dx*pixelsX+f*mx,dy=a.dy*pixelsY+f*my;
                if(Math.Max(x,x+limit*dx)<0 || Math.Min(x,x+limit*dx)>=mask.width ||
                   Math.Max(y,y+limit*dy)<0 || Math.Min(y,y+limit*dy)>=mask.height)continue;
                int steps=(int)Math.Ceiling(2*limit*Math.Max(Math.Abs(dx),Math.Abs(dy)));
                if(steps==0)continue;
                double dt=limit/steps;
                bool clear=x<0 || x>=mask.width || y<0 || y>=mask.height ||
                           mask.alpha[(int)y*mask.width+(int)x]<128;
                for(int m=1;m<=steps;m++) {
                    double u=x+dx*(m*dt),v=y+dy*(m*dt);
                    if(u<0 || u>=mask.width || v<0 || v>=mask.height ||
                       mask.alpha[(int)v*mask.width+(int)u]<128)clear=true;
                    else if(clear) {
                        // Resolve the contact to within 1/32 of a pixel. A
                        // whole integration step would make the edge jitter
                        // as the cursor travels beyond a printed detail.
                        double lo=(m-1)*dt,hi=m*dt;
                        for(int sub=0;sub<4;sub++) {
                            double mid=(lo+hi)*.5;
                            u=x+dx*mid;v=y+dy*mid;
                            if(u<0 || u>=mask.width || v<0 || v>=mask.height ||
                                mask.alpha[(int)v*mask.width+(int)u]<128)lo=mid;
                            else hi=mid;
                        }
                        Restrict(lo*.9999,"artwork");break;
                    }
                }
            }
        }
        void Contacts(Block p,Block s,double separation) {
            bool same=p.ring==s.ring;
            for(int i=p.first;i<p.end;i++) {
                Vertex a=vertices[i];
                if(a.dx==0 && a.dy==0 && !s.moving)continue;
                double x=a.x+limit*a.dx,y=a.y+limit*a.dy;
                double left=Math.Min(a.x,x)-separation,right=Math.Max(a.x,x)+separation;
                double top=Math.Min(a.y,y)-separation,bottom=Math.Max(a.y,y)+separation;
                if(left>s.right || right<s.left || top>s.bottom || bottom<s.top)continue;
                for(int j=s.first;j<s.end;j++) {
                    if(i==j || a.previous==j)continue;
                    Vertex b=vertices[j],c=vertices[b.next];
                    if(a.dx==b.dx && b.dx==c.dx && a.dy==b.dy && b.dy==c.dy)continue;
                    if((b.x<left && c.x<left && b.x+b.dx*limit<left && c.x+c.dx*limit<left) ||
                       (b.x>right && c.x>right && b.x+b.dx*limit>right && c.x+c.dx*limit>right) ||
                       (b.y<top && c.y<top && b.y+b.dy*limit<top && c.y+c.dy*limit<top) ||
                       (b.y>bottom && c.y>bottom && b.y+b.dy*limit>bottom && c.y+c.dy*limit>bottom))continue;
                    double radius=separation;
                    if(same) {
                        double detour=Math.Abs(a.arc-b.arc);
                        detour=Math.Min(detour,perimeter[p.ring]-detour);
                        // At least one face must point across the slot.
                        // Compression along a straight edge is not a return.
                        // For short detours require a genuine bottleneck.
                        double u=a.x-b.x,v=a.y-b.y;
                        double d=(detour<Math.PI*gap ? .22 : .82)*Math.Sqrt(u*u+v*v);
                        if(detour<gap || Math.Abs(u*(c.x-b.x)+v*(c.y-b.y))>d*b.length ||
                           Math.Abs(u*(vertices[a.next].x-a.x)+v*(vertices[a.next].y-a.y))>d*a.length)
                            radius=0;
                    }
                    Contact(a,b,c,radius);
                }
            }
        }
        void Contact(Vertex a,Vertex b,Vertex c,double radius) {
            // Keep the point and chord on opposite sides of a supporting
            // normal. Test both chord ends while they move, so a large
            // displacement cannot tunnel through another outline.
            double ex=c.x-b.x,ey=c.y-b.y;
            double x=a.x-b.x,y=a.y-b.y;
            double t=Math.Max(0,Math.Min(1,(x*ex+y*ey)/(ex*ex+ey*ey+1e-24)));
            double nx=x-t*ex,ny=y-t*ey;
            double d2=nx*nx+ny*ny;
            if(d2<1e-20)return;
            double vb=(b.dx-a.dx)*nx+(b.dy-a.dy)*ny,vc=(c.dx-a.dx)*nx+(c.dy-a.dy)*ny;
            if(vb<=0 && vc<=0)return;
            double target=Math.Min(.9999*d2,radius*Math.Sqrt(d2));
            double separation=x*nx+y*ny-target;
            double end=separation-ex*nx-ey*ny;
            if(vb*limit<=separation && vc*limit<=end)return;
            // Endpoints outside the band swept by the drag cannot make
            // contact, even when they approach the supporting plane.
            double vx=vb>vc?b.dx-a.dx:c.dx-a.dx,vy=vb>vc?b.dy-a.dy:c.dy-a.dy;
            double area=x*vy-y*vx,area2=area-ex*vy+ey*vx;
            double band=(radius+1e-7)*Math.Sqrt(vx*vx+vy*vy);
            if((area>band && area2>band) || (area< -band && area2< -band))return;
            string reason=radius==0?"curve fold":colors[a.ring]==colors[b.ring]?trimReason:"line spacing";
            if(vb>0)Restrict(.9999*separation/vb,reason);
            if(vc>0)Restrict(.9999*end/vc,reason);
        }
    }
}
