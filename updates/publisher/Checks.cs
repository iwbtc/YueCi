static class Checks
{
    public static void Run()
    {
        int n = 0;
        var random = new Random(15);
        void Test(byte[] before, byte[] after, bool compact = false)
        {
            using var patch = new MemoryStream();
            if (!Delta.Create(before,after,patch) || compact && patch.Length >= after.Length/10)
                throw new Exception("增量包过大");
            patch.Position = 0;
            Delta.Verify(patch,before,after);
            if (after.Length > 0)
            {
                patch.Position=0;
                var wrong = after.ToArray();
                wrong[after.Length/2]^=1;
                bool rejected=false;
                try { Delta.Verify(patch,before,wrong); }
                catch (InvalidDataException) { rejected=true; }
                if (!rejected) throw new Exception("未拒绝错误的目标文件");
            }
            n++;
        }
        byte[] data = new byte[1024*1024];
        random.NextBytes(data);
        Test(data,data,true);
        Test(data,[1,2,3,..data.AsSpan(0,900000),4,5,..data.AsSpan(900003)],true);
        Test(data,[..data.AsSpan(700000),..data.AsSpan(0,700000)],true);
        Test([],[]);
        Test([],data[..17]);
        Test(data[..17],[]);
        Test(new byte[50000],new byte[53000],true);
        for (int i=0;i<150;i++)
        {
            int size=random.Next(1,200_000);
            var copy=data[..size]; var pos=random.Next(size);
            var inserted=new byte[random.Next(0,1024)];
            random.NextBytes(inserted);
            Test(copy,[..copy.AsSpan(0,pos),..inserted,..copy.AsSpan(random.Next(pos,size))]);
        }
        Console.WriteLine($"通过 {n} 组补丁还原与错误目标检查");
    }
}
