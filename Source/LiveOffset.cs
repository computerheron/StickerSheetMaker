using System;
using System.Drawing;
using System.Collections.Generic;

namespace StickerSheet {
    // Follow the level set of the actual distance to the moved red contour.
    // A fixed-width brush displacement on both lines would pinch steep bends.
    // Trace just cells touching the offset, independent of canvas pixel count.
    // The worker recomputes the final fitted curves and cut checks on release.
    internal sealed class LiveOffset {
        struct Edge {
            public double x,y,dx,dy,k;
        }
        struct Node {
            public double left,top,right,bottom;
            public int start,end;
            public double Distance2(double x,double y) {
                double dx=x<left?left-x:x>right?x-right:0;
                double dy=y<top?top-y:y>bottom?y-bottom:0;
                return dx*dx+dy*dy;
            }
        }
        Edge[] edges=new Edge[0];
        Node[] nodes=new Node[0];
        readonly List<PointF> path=new List<PointF>();
        int count,nearest;
        double length;

        void Build(int node,int start,int end) {
            int mid=(start+end)/2;
            if(end-start<=8) {
                var e=edges[start];
                double left=e.x,top=e.y,right=e.x,bottom=e.y;
                for(int i=start;i<end;i++) {
                    e=edges[i];double x=e.x+e.dx,y=e.y+e.dy;
                    if(x<left)left=x;if(x>right)right=x;
                    if(y<top)top=y;if(y>bottom)bottom=y;
                }
                nodes[node]=new Node{left=left,top=top,right=right,bottom=bottom,start=start,end=end};
                return;
            }
            int j=node*2;
            Build(j,start,mid);Build(j+1,mid,end);
            Node a=nodes[j],b=nodes[j+1];
            nodes[node]=new Node{left=Math.Min(a.left,b.left),top=Math.Min(a.top,b.top),
                right=Math.Max(a.right,b.right),bottom=Math.Max(a.bottom,b.bottom)};
        }
        void Index(PointF[] points) {
            count=points.Length;length=0;nearest=0;
            if(edges.Length<count)edges=new Edge[count];
            if(nodes.Length<count+8)nodes=new Node[count+8];
            PointF p=points[count-1];
            for(int i=0;i<count;i++) {
                PointF q=points[i];
                double dx=(double)q.X-p.X,dy=(double)q.Y-p.Y,d=dx*dx+dy*dy;
                length+=Math.Sqrt(d);
                edges[i]=new Edge{x=p.X,y=p.Y,dx=dx,dy=dy,k=d>0?1/d:0};
                p=q;
            }
            Build(1,0,count);
        }
        double Segment(int i,double x,double y) {
            Edge e=edges[i];x-=e.x;y-=e.y;
            double t=(x*e.dx+y*e.dy)*e.k;
            if(t>0) {
                if(t>1)t=1;
                x-=t*e.dx;y-=t*e.dy;
            }
            return x*x+y*y;
        }
        double Search(int node,double x,double y,double best) {
            int end=nodes[node].end;
            if(end>0) {
                for(int i=nodes[node].start;i<end;i++) {
                    double d=Segment(i,x,y);
                    if(d<best){best=d;nearest=i;}
                }
            } else {
                int a=node*2,b=a+1;
                double da=nodes[a].Distance2(x,y),db=nodes[b].Distance2(x,y);
                if(da<db) {
                    if(da<best)best=Search(a,x,y,best);
                    if(db<best)best=Search(b,x,y,best);
                } else {
                    if(db<best)best=Search(b,x,y,best);
                    if(da<best)best=Search(a,x,y,best);
                }
            }
            return best;
        }
        double Distance(double x,double y) {
            return Math.Sqrt(Search(1,x,y,Segment(nearest,x,y)));
        }
        // On an interior ring, offset inwards from the perimeter of the
        // opening. Start at a point within the hole with ample clearance.
        bool HoleSeed(double radius,double h,out double x,out double y) {
            Node box=nodes[1];x=y=0;
            if(Math.Min(box.right-box.left,box.bottom-box.top)<=2*radius)return false;
            double best=radius+h*.2;
            var cuts=new List<double>();
            for(int row=1;row<16;row++) {
                double cy=box.top+(box.bottom-box.top)*row/16;
                cuts.Clear();
                for(int i=0;i<count;i++) {
                    Edge e=edges[i];
                    if((e.y>cy)!=(e.y+e.dy>cy))
                        cuts.Add(e.x+e.dx*(cy-e.y)/e.dy);
                }
                cuts.Sort();
                for(int i=1;i<cuts.Count;i+=2) {
                    if(cuts[i]-cuts[i-1]<2*best)continue;
                    double cx=(cuts[i]+cuts[i-1])*.5,d=Distance(cx,cy);
                    if(d>best){x=cx;y=cy;best=d;}
                }
            }
            if(best<=radius+h*.2)return false;
            // Walk towards the wall without skipping across the offset.
            for(int step=0;step<1024;step++) {
                double d=Distance(x,y)-radius;
                if(d<0)return true;
                x-=Math.Max(h,d);
            }
            return false;
        }
        PointF[] Trace(double radius,double h,bool hole) {
            double x=0,y=0;
            if(hole) {
                if(!HoleSeed(radius,h,out x,out y))return null;
            } else {
                x=nodes[1].left-radius-h*.5;
                for(int i=0;i<count;i++)if(edges[i].x==nodes[1].left){y=edges[i].y;break;}
            }
            // The first horizontal edge crosses the desired level set. On
            // each step rotate that edge into its continuation. Keep the
            // cell diagonal below the offset to stay on the selected side.
            double a=Distance(x,y)-radius,b=Distance(x+h,y)-radius;
            if(hole){a=-a;b=-b;}
            if(a<=0 || b>0)return null;
            int ax=0,ay=0,ux=1,uy=0;
            path.Clear();
            int max=(int)Math.Min(300000,64+4*(length+2*Math.PI*radius)/h);
            do {
                double t=a/(a-b);
                path.Add(new PointF((float)(x+(ax+ux*t)*h),(float)(y+(ay+uy*t)*h)));
                int cx=ax-uy,cy=ay+ux;
                double c=Distance(x+cx*h,y+cy*h)-radius;
                double d=Distance(x+(cx+ux)*h,y+(cy+uy)*h)-radius;
                if(hole){c=-c;d=-d;}
                if(c>0 && d<=0) {
                    ax=cx;ay=cy;a=c;b=d;
                } else if(c<=0 && (d<=0 || a+b+c+d<=0)) {
                    int old=ux;ux=-uy;uy=old;b=c;
                } else {
                    ax=cx+ux;ay=cy+uy;
                    int old=ux;ux=uy;uy=-old;a=d;
                }
                if(path.Count>max)return null;
            } while(ax!=0 || ay!=0 || ux!=1 || uy!=0);
            return path.Count>=3?path.ToArray():null;
        }
        public PointF[][] Follow(PointF[][] inner,double fraction,float units) {
            if(inner.Length==0 || fraction<=0)return null;
            Index(inner[0]);
            var box=nodes[1];
            // The final long side includes the outer allowance at both
            // ends. Keep the physical allowance when a pull changes it.
            double gap=Math.Max(box.right-box.left,box.bottom-box.top)*fraction;
            if(gap<=0)return null;
            double h=Math.Min(gap*.55,Math.Max(.00032,Math.Min(.0025,1.25/units)));
            var outside=Trace(gap,h,false);
            if(outside==null)return null;
            var curves=new List<PointF[]>{outside};
            for(int i=1;i<inner.Length;i++) {
                Index(inner[i]);
                var hole=Trace(gap,h,true);
                if(hole!=null)curves.Add(hole);
            }
            return curves.ToArray();
        }
    }
}
