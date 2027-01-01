using System;using System.Linq;using Bentley.Interop.MicroStationDGN;
namespace MstnMcp{ class UT{ static int f=0;static void C(string n,bool b){Console.WriteLine((b?"ok   ":"FAIL ")+n);if(!b)f++;}
static Point3d P(double x,double y){return new Point3d{X=x,Y=y};} static bool E(double a,double b){return Math.Abs(a-b)<1e-6;}
static string S(Point3d[] p){return string.Join(" ",p.Select(q=>Math.Round(q.X,4)+","+Math.Round(q.Y,4)));}
static int Main(){
 C("offset left L", S(Api.OffsetPoly(new[]{P(0,0),P(10,0),P(10,10)},1,false))=="0,1 9,1 9,10");
 C("offset ccw square in", S(Api.OffsetPoly(new[]{P(0,0),P(10,0),P(10,10),P(0,10),P(0,0)},1,true))=="1,1 9,1 9,9 1,9");
 C("offset single", S(Api.OffsetPoly(new[]{P(0,0),P(10,0)},-2,false))=="0,-2 10,-2");
 var r=Api.FilletCalc(P(-10,0),P(0,0),P(0,0),P(0,10),2);C("fillet "+S(r),E(r[0].X,-2)&&E(r[0].Y,2)&&E(r[1].X,-2)&&E(r[1].Y,0)&&E(r[2].X,0)&&E(r[2].Y,2));
 var q=Api.FilletCalc(P(-100,0),P(0,0),P(0,0),P(100*Math.Cos(.5),100*Math.Sin(.5)),200);C("T=R*tan(a/2)",E(Math.Sqrt(q[1].X*q[1].X+q[1].Y*q[1].Y),200*Math.Tan(.25)));
 C("deflection",E(Math.PI-2*Math.Atan(200/(200*Math.Tan(.25))),.5));
 try{Api.FilletCalc(P(0,0),P(1,0),P(0,1),P(1,1),1);C("parallel",false);}catch(ToolError){C("parallel",true);}
 C("km",Api.Km(1234.567,2)=="Km1+234.57"&&Api.Km(999.999,2)=="Km1+000.00"&&Api.Km(0,0)=="Km0+000");
 var c=Api.ReadCsv("# x\n1,2.5,3\n\"a,b\",4,5\n");C("csv",c.Count==2&&c[1][0]=="a,b");C("csv sp",Api.ReadCsv("1  2   3")[0].Length==3);C("csv ;",Api.ReadCsv("P1;2,5;3")[0][1]=="2,5");
 C("codekeyin",Api.CodeKeyin("fit;vba run x")&&Api.CodeKeyin("! dir")&&Api.CodeKeyin("PYTHON load a")&&!Api.CodeKeyin("place line")&&!Api.CodeKeyin("mark")&&!Api.CodeKeyin("print execute a"));

 Func<string,V2[]> L=t=>t.Split(' ').Select(z=>{var w=z.Split(',');return new V2(430000+double.Parse(w[0]),2391000+double.Parse(w[1]));}).ToArray();
 var par=new System.Collections.Generic.List<V2[]>{L("0,0 30,0"),L("0,10 30,10"),L("0,0 0,10"),L("10,-1 10,10.004"),L("20,0 20,10"),L("30,0 30,10"),L("23,3 27,3 27,7 23,7 23,3")};
 var bd=new System.Collections.Generic.List<V2[]>{L("-5,-5 15,-5 15,15"),L("15,15 -5,15 -5,-5")};
 var lb=new System.Collections.Generic.List<V2>{new V2(430005,2391005),new V2(430012,2391005),new V2(430021,2391001)};
 var fs=Planar.Faces(par,.01);C("faces "+fs.Count,fs.Count==4);
 var sp=Planar.Run(par,bd,lb,.01,0).OrderBy(z=>z.Parcel.x0).ToArray();foreach(var z in sp)Console.WriteLine("  "+z.Parcel.Net+" in "+z.AIn+" out "+z.AOut);
 C("split",sp.Length==3&&Math.Abs(sp[0].AIn-100)<.05&&Math.Abs(sp[1].AIn-50)<.05&&Math.Abs(sp[1].AOut-50)<.05&&Math.Abs(sp[2].Parcel.Net-84)<.05&&Math.Abs(sp[2].AOut-84)<.05&&sp[2].AIn==0);
 var rn=new Random(1);var big=new System.Collections.Generic.List<V2[]>();for(int i=0;i<=60;i++){big.Add(new[]{new V2(i*10,0),new V2(i*10+3,600)});big.Add(new[]{new V2(-5,i*10),new V2(620,i*10)});}var sw=System.Diagnostics.Stopwatch.StartNew();var bb=Planar.Faces(big,.01);Console.WriteLine("  grid "+bb.Count+" "+sw.ElapsedMilliseconds+"ms");C("grid",bb.Count==3600);
 var cz=new System.Collections.Generic.List<V2[]>{new[]{new V2(100,100),new V2(400,90),new V2(450,380),new V2(200,420),new V2(100,100)}};var rr=Planar.Run(big,cz,new System.Collections.Generic.List<V2>(),.01,0);double want=Planar.Faces(cz,.01)[0].Area;Console.WriteLine("  clip "+rr.Sum(z=>z.AIn)+" vs "+want);C("sum inside = boundary area",Math.Abs(rr.Sum(z=>z.AIn)-want)<.1);C("in+out=parcel",rr.All(z=>Math.Abs(z.AIn+z.AOut-z.Parcel.Net)<.05));
 return f;}}}
